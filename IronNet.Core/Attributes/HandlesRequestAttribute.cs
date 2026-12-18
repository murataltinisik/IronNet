namespace IronNet.Core.Attributes;

/// <summary>
/// Names the MediatR request an action sends, for the OpenAPI document
/// (IronNet.OpenApi), when it cannot be found on its own: a request built in
/// another method or a service. Actions that take the request as a parameter
/// or create it in their body need no attribute.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class HandlesRequestAttribute(Type requestType) : Attribute
{
    public Type RequestType { get; } = requestType;
}

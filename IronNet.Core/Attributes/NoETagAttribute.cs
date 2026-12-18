namespace IronNet.Core.Attributes;

/// <summary>
/// ETagMiddleware leaves this endpoint alone: no buffering, no ETag, no 304.
/// For streamed responses (IAsyncEnumerable, server-sent JSON) that must reach
/// the client as they are written.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NoETagAttribute : Attribute;

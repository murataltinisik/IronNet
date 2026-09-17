namespace IronNet.Core.Interfaces;

/// <summary>
/// Implemented by commands that support idempotent execution, carrying
/// the client-supplied key used to detect and deduplicate retried requests.
/// </summary>
public interface IIdempotentRequest
{
    string IdempotencyKey { get; }
}
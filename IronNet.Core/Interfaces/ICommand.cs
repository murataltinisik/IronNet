using MediatR;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Marks a MediatR request as a command — an operation that changes
/// state (create, update, delete). Used by TransactionBehavior to
/// determine which requests require a SaveChangesAsync call after
/// the handler completes. Queries should implement plain IRequest&lt;T&gt;
/// instead, without this marker.
/// </summary>
public interface ICommand<out TResponse> : IRequest<TResponse>
{
}
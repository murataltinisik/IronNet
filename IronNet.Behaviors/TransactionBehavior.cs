using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Automatically commits pending changes to the database after a command
/// completes successfully, so handlers no longer need to call
/// IUnitOfWork.SaveChangesAsync manually. Queries are left untouched,
/// since they never modify state.
/// </summary>
public class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly IUnitOfWork _unitOfWork;

    public TransactionBehavior(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        // Run the handler first. If it throws, execution never reaches the
        // SaveChangesAsync call below, so no partial changes are persisted.
        var response = await next(cancellationToken);

        // Queries never mutate state, so there's nothing to persist —
        // skip the extra database round-trip entirely.
        if (request is not ICommand<TResponse>) return response;

        // This is a command: commit whatever changes the handler staged
        // on the change tracker (Add/Update/Delete) to the database.
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return response;
    }
}
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Runs every command (ICommand&lt;T&gt;) in one database transaction and
/// commits it after the handler succeeds, so handlers never call
/// SaveChangesAsync themselves. Everything the handler saves — even when it
/// saves more than once — is committed together or rolled back together.
/// Queries pass through untouched (no transaction, no extra round-trip).
/// <para>
/// With a retrying execution strategy (EnableRetryOnFailure) a transient
/// failure re-runs the rest of the pipeline from a clean change tracker; keep
/// non-database side effects (mails, HTTP calls) after the commit, e.g. in a
/// behavior registered outside this one, or make them idempotent.
/// </para>
/// </summary>
public class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly IUnitOfWork _unitOfWork;

    public TransactionBehavior(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is not ICommand<TResponse>) return await next(cancellationToken);

        return await _unitOfWork.ExecuteInTransactionAsync(ct => next(ct), cancellationToken);
    }
}

using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Pagination;
using MediatR;

namespace IronNet.Behaviors;

public class PaginationGuardBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : IRequest<TResponse> where TResponse : class
{
    // Upper bound for items per page, applied across the whole application.
    private const int MaxPageSize = 100;
    
    private readonly ILocalizationService _localizationService;
    
    public PaginationGuardBehavior(ILocalizationService localizationService)
    {
        _localizationService = localizationService;
    }
    
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if(request is not IPaginatedRequest paginatedRequest) return await next(cancellationToken);
        
        // Reject rather than silently clamp: a client asking for 1000 items
        // and quietly receiving 100 could wrongly assume it got everything.
        if (paginatedRequest.Size > MaxPageSize)
            throw new PageSizeExceededException(
                _localizationService.Translate("Exceptions.Pagination.PageSizeExceeded", MaxPageSize));
        
        return await next(cancellationToken);
    }
}
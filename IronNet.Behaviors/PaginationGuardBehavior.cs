using IronNet.Behaviors.Options;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Pagination;
using MediatR;
using Microsoft.Extensions.Options;

namespace IronNet.Behaviors;

/// <summary>
/// Rejects paginated requests (IPagedRequest / IPaginatedRequest) whose page
/// or size is below 1, or whose size exceeds PaginationOptions.MaxPageSize.
/// Rejects rather than silently clamps: a client asking for 1000 items and
/// quietly receiving 100 could wrongly assume it got everything.
/// </summary>
public class PaginationGuardBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private readonly ILocalizationService _localizationService;
    private readonly PaginationOptions _options;

    public PaginationGuardBehavior(ILocalizationService localizationService)
        : this(localizationService, Microsoft.Extensions.Options.Options.Create(new PaginationOptions())) { }

    public PaginationGuardBehavior(ILocalizationService localizationService, IOptions<PaginationOptions> options)
    {
        _localizationService = localizationService;
        _options = options.Value;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is ICursorPagedRequest cursorRequest)
            CheckSize(cursorRequest.Size);

        if (request is not IPagedRequest paginatedRequest) return await next(cancellationToken);

        if (paginatedRequest.Page < 1 || paginatedRequest.Size < 1)
            throw new InvalidPaginationException(
                _localizationService.Translate("Exceptions.Pagination.Invalid"));

        if (paginatedRequest.Size > _options.MaxPageSize)
            throw new PageSizeExceededException(
                _localizationService.Translate("Exceptions.Pagination.PageSizeExceeded", _options.MaxPageSize));

        return await next(cancellationToken);
    }

    private void CheckSize(int size)
    {
        if (size < 1)
            throw new InvalidPaginationException(_localizationService.Translate("Exceptions.Pagination.Invalid"));
        if (size > _options.MaxPageSize)
            throw new PageSizeExceededException(
                _localizationService.Translate("Exceptions.Pagination.PageSizeExceeded", _options.MaxPageSize));
    }
}

using System.Diagnostics;
using IronNet.Behaviors.Options;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Behaviors;

/// <summary>
/// Measures how long each request takes, logging a warning when it exceeds
/// PerformanceOptions.SlowRequestThresholdMs, and records the request as a
/// tracing Activity ("mediatr.request") on <see cref="IronNetDiagnostics"/>.
/// Relies on the application's own logging pipeline for storage.
/// </summary>
public class PerformanceBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly ILogger<PerformanceBehavior<TRequest, TResponse>> _logger;
    private readonly PerformanceOptions _options;

    public PerformanceBehavior(ILogger<PerformanceBehavior<TRequest, TResponse>> logger)
        : this(logger, Microsoft.Extensions.Options.Options.Create(new PerformanceOptions())) { }

    public PerformanceBehavior(ILogger<PerformanceBehavior<TRequest, TResponse>> logger, IOptions<PerformanceOptions> options)
    {
        _logger = logger;
        _options = options.Value;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        string requestName = typeof(TRequest).Name;
        using var activity = IronNetDiagnostics.ActivitySource.StartActivity($"mediatr {requestName}");
        activity?.SetTag("mediatr.request", requestName);

        long started = Stopwatch.GetTimestamp();

        try
        {
            var response = await next(cancellationToken);
            activity?.SetStatus(ActivityStatusCode.Ok);
            return response;
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            throw;
        }
        finally
        {
            long elapsedMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            if (elapsedMs > _options.SlowRequestThresholdMs)
            {
                _logger.LogWarning(
                    "Slow request: {RequestName} took {ElapsedMilliseconds}ms",
                    requestName,
                    elapsedMs);
            }
        }
    }
}

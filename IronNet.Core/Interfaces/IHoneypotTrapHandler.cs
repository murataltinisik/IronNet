namespace IronNet.Core.Interfaces;

/// <summary>
/// Invoked when a request hits a honeypot trap endpoint — a decoy route
/// that no legitimate client ever calls. Implemented by the consuming
/// application, since the actual action taken (logging, blacklisting
/// the caller, alerting, etc.) depends on application-specific
/// infrastructure that IronNet itself has no knowledge of. Takes plain
/// primitives rather than HttpContext, so IronNet.Core stays free of
/// any ASP.NET Core dependency.
/// </summary>
public interface IHoneypotTrapHandler
{
    /// <summary>
    /// Called when a request reaches a trap endpoint. Implementations
    /// typically log the event and block the caller from making
    /// further requests.
    /// </summary>
    /// <param name="ipAddress">The caller's IP address.</param>
    /// <param name="path">The trap path that was requested.</param>
    /// <param name="userAgent">The caller's User-Agent header, if present.</param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    Task OnTrapHitAsync(string ipAddress, string path, string? userAgent, CancellationToken cancellationToken);
}
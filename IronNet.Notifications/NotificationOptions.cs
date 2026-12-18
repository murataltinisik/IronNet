using IronNet.Core.Options;

namespace IronNet.Notifications;

/// <summary>Bound from "IronNet:Services:Notifications".</summary>
public class NotificationOptions : IValidatedOptions
{
    /// <summary>Largest page a client can ask for.</summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>Claim SignalR uses as the user id (Clients.User); the same claim as ICurrentUserService.UserId.</summary>
    public string UserIdClaim { get; set; } = System.Security.Claims.ClaimTypes.NameIdentifier;

    /// <summary>
    /// Deliver e-mail/SMS/push through the background job queue when one is
    /// registered (retries, does not slow the request). Off: delivered inline,
    /// failures are logged.
    /// </summary>
    public bool QueueExternalChannels { get; set; } = true;

    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(MaxPageSize, 1, "MaxPageSize")
        .Required(UserIdClaim, "UserIdClaim");
}

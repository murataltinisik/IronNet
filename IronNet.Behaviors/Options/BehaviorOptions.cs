using IronNet.Core.Options;
namespace IronNet.Behaviors.Options;

/// <summary>Global request limit per caller IP and request type. Section "IronNet:Behaviors:RateLimit".</summary>
public class RateLimitOptions : IValidatedOptions
{
    /// <summary>Requests allowed per window, unless the request has [RateLimit].</summary>
    public int MaxRequests { get; set; } = 10;

    /// <summary>Counting window and first ban length, in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>Upper bound for the exponentially growing ban, in hours.</summary>
    public int MaxBanHours { get; set; } = 24;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(MaxRequests, 1, "MaxRequests")
        .AtLeast(WindowSeconds, 1, "WindowSeconds");
}

/// <summary>Per-account login protection. Section "IronNet:Behaviors:BruteForce".</summary>
public class BruteForceOptions : IValidatedOptions
{
    /// <summary>Failed attempts allowed before the first lockout.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>First lockout; doubles with every further failure.</summary>
    public int BaseLockoutMinutes { get; set; } = 1;

    public int MaxLockoutMinutes { get; set; } = 30;

    /// <summary>
    /// How long failures are remembered. Must be well above MaxLockoutMinutes,
    /// otherwise the counter expires during a lockout and the escalation resets.
    /// </summary>
    public int AttemptWindowMinutes { get; set; } = 60;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(MaxAttempts, 1, "MaxAttempts")
        .AtLeast(BaseLockoutMinutes, 1, "BaseLockoutMinutes")
        .When(MaxLockoutMinutes < BaseLockoutMinutes, "MaxLockoutMinutes: must not be below BaseLockoutMinutes.")
        .AtLeast(AttemptWindowMinutes, 1, "AttemptWindowMinutes");
}

/// <summary>Section "IronNet:Behaviors:Pagination".</summary>
public class PaginationOptions : IValidatedOptions
{
    public int MaxPageSize { get; set; } = 100;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(MaxPageSize, 1, "MaxPageSize");
}

/// <summary>Section "IronNet:Behaviors:Performance".</summary>
public class PerformanceOptions
{
    /// <summary>Requests slower than this are logged as warnings.</summary>
    public int SlowRequestThresholdMs { get; set; } = 500;
}

/// <summary>Bound from "IronNet:Behaviors:TwoFactor".</summary>
public class TwoFactorOptions
{
    /// <summary>
    /// Users in these roles must have signed in with a second factor for every
    /// request (except [AllowAnonymousRequest] and [AllowWithoutTwoFactor]
    /// requests), e.g. ["SUPER_ADMIN"].
    /// </summary>
    public string[] RequiredForRoles { get; set; } = [];
}

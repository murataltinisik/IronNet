using IronNet.Core.Options;

namespace IronNet.Core.Impersonation;

/// <summary>Claims of an impersonation token.</summary>
public static class ImpersonationClaims
{
    /// <summary>The admin acting as the user (RFC 8693 "act", flattened to the actor's id).</summary>
    public const string Actor = "act";
    /// <summary>Impersonation session id; ending the session invalidates the token.</summary>
    public const string Session = "imp";
}

/// <summary>Bound from "IronNet:Impersonation".</summary>
public class ImpersonationOptions : IValidatedOptions
{
    /// <summary>Longest session; there is no refresh token, the admin starts a new one.</summary>
    public int MaxMinutes { get; set; } = 30;
    public int DefaultMinutes { get; set; } = 15;
    /// <summary>Users with these roles cannot be impersonated (another admin's powers must not be borrowed).</summary>
    public string[] ProtectedRoles { get; set; } = ["SUPER_ADMIN"];
    /// <summary>Only queries are allowed while impersonating: support can see what the user sees, not act as them.</summary>
    public bool ReadOnly { get; set; }
    /// <summary>Shortest accepted reason ("ticket #4512: user cannot see invoices").</summary>
    public int MinimumReasonLength { get; set; } = 10;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Between(MaxMinutes, 1, 24 * 60, "MaxMinutes")
        .Between(DefaultMinutes, 1, MaxMinutes, "DefaultMinutes")
        .AtLeast(MinimumReasonLength, 0, "MinimumReasonLength");
}

public enum ImpersonationEventKind { Started, Ended, Request, Denied }

public sealed record ImpersonationEvent(
    ImpersonationEventKind Kind, string SessionId, string ActorId, string TargetUserId,
    DateTimeOffset OccurredAt, string? Reason = null, string? Request = null);

/// <summary>Where impersonation events go (audit table, SIEM…). Without one they are logged.</summary>
public interface IImpersonationAuditSink
{
    Task WriteAsync(ImpersonationEvent entry, CancellationToken cancellationToken);
}

/// <summary>Marks requests that an admin must never run as someone else (password, 2FA, payments, account deletion).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class DenyWhileImpersonatingAttribute : Attribute;

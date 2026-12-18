namespace IronNet.Core.Exceptions;

/// <summary>
/// Thrown by SqlInjectionGuardBehavior when a request field contains a
/// high-confidence SQL injection payload. The request is rejected as a
/// whole instead of having the text silently rewritten, so legitimate data
/// is never corrupted.
/// </summary>
public class SuspiciousInputException : SafeException
{
    /// <summary>The request property (dotted path, e.g. "Address.Street") that triggered the guard.</summary>
    public string PropertyPath { get; }

    public SuspiciousInputException(string message, string propertyPath) : base(message)
        => PropertyPath = propertyPath;
}

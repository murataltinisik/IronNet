using IronNet.Core.Exceptions;

namespace IronNet.Authentication;

/// <summary>
/// A failed external login or passkey ceremony (400). The message is safe to
/// show; details that would help an attacker stay out of it.
/// </summary>
public class AuthenticationFailedException(string message) : SafeException(message);

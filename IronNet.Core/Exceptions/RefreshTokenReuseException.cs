namespace IronNet.Core.Exceptions;

/// <summary>
/// Thrown when a refresh token that was already used is presented again
/// — a strong signal that the token was stolen, since a legitimate
/// client never reuses a rotated-out token. The entire token family is
/// revoked as a response.
/// </summary>
public class RefreshTokenReuseException : SafeException
{
    public RefreshTokenReuseException(string message) : base(message) { }
}
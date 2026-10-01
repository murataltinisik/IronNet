namespace IronNet.Core.Security;

public interface IBruteForceProtectedRequest
{
    // The identifier the client typed to log in (username or email),
    // used as the key for the per-account failed-attempt counter.
    string LoginIdentifier { get; }
}
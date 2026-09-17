namespace IronNet.Core.Ssh;

/// <summary>
/// Represents the connection details for an SSH session, supplied by
/// the caller at the point of use rather than fixed in configuration.
/// </summary>
public record SshConnectionInfo(
    string Host,
    string Username,
    string Password,
    int Port = 22,
    int TimeoutInSeconds = 30
);
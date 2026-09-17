namespace IronNet.Core.Ssh;

/// <summary>
/// Represents an open SSH session, allowing multiple commands to be
/// executed without reconnecting for each one. Dispose to close the
/// underlying connection.
/// </summary>
public interface ISshSession : IDisposable
{
    bool IsConnected { get; }

    /// <summary>
    /// Executes a command on this already-open session.
    /// </summary>
    Task<SshCommandResult> ExecuteAsync(string command, CancellationToken cancellationToken = default);
}
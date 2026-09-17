using IronNet.Core.Ssh;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for executing commands on a remote server over SSH.
/// Connection details are supplied per call, allowing the same service
/// to connect to different servers without reconfiguration.
/// </summary>
public interface ISshService
{
    /// <summary>
    /// Opens a persistent SSH session for executing multiple commands
    /// without reconnecting each time. The caller is responsible for
    /// disposing the returned session once finished.
    /// </summary>
    Task<ISshSession> ConnectAsync(SshConnectionInfo connectionInfo, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a connection, executes a single command, and closes the
    /// connection automatically. Convenient for one-off commands where
    /// keeping the session open isn't needed.
    /// </summary>
    Task<SshCommandResult> ExecuteAsync(SshConnectionInfo connectionInfo, string command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a connection, executes multiple commands sequentially on the
    /// same session, and closes the connection automatically. More
    /// efficient than calling <see cref="ExecuteAsync(SshConnectionInfo, string, CancellationToken)"/>
    /// repeatedly, since only one connection is established.
    /// </summary>
    Task<IReadOnlyList<SshCommandResult>> ExecuteManyAsync(SshConnectionInfo connectionInfo, IEnumerable<string> commands, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tests whether a connection can be successfully established with
    /// the given credentials, without executing any command.
    /// </summary>
    Task<bool> TestConnectionAsync(SshConnectionInfo connectionInfo, CancellationToken cancellationToken = default);
}
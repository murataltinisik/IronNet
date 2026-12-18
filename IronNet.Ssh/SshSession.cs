using IronNet.Core.Interfaces;
using IronNet.Core.Ssh;
using Renci.SshNet;

namespace IronNet.Ssh;

/// <summary>
/// An open SSH connection that can run several commands. Dispose it to
/// disconnect. Cancelling a command's token stops the remote command.
/// </summary>
public class SshSession : ISshSession
{
    private readonly SshClient _client;
    private bool _disposed;

    internal SshSession(SshClient client)
    {
        _client = client;
    }

    public bool IsConnected => !_disposed && _client.IsConnected;

    public async Task<SshCommandResult> ExecuteAsync(string command, CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
            throw new InvalidOperationException("The SSH session is not connected.");

        using var sshCommand = _client.CreateCommand(command);
        await sshCommand.ExecuteAsync(cancellationToken);

        return new SshCommandResult(
            Output: sshCommand.Result,
            Error: sshCommand.Error,
            ExitCode: sshCommand.ExitStatus);
    }

    public void Dispose()
    {
        if (_disposed) return;

        if (_client.IsConnected)
        {
            _client.Disconnect();
        }

        _client.Dispose();
        _disposed = true;

        GC.SuppressFinalize(this);
    }
}

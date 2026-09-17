using IronNet.Core.Interfaces;
using IronNet.Core.Ssh;
using Renci.SshNet;

namespace IronNet.Ssh;

/// <summary>
/// Wraps an already-connected SshClient, exposing command execution
/// while keeping the connection open across multiple calls.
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

        return await Task.Run(() =>
        {
            using var sshCommand = _client.CreateCommand(command);
            string output = sshCommand.Execute();

            return new SshCommandResult(
                Output: output,
                Error: sshCommand.Error,
                ExitCode: sshCommand.ExitStatus);
        }, cancellationToken);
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
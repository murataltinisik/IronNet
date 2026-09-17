using IronNet.Core.Interfaces;
using IronNet.Core.Ssh;
using Renci.SshNet;

namespace IronNet.Ssh;

/// <summary>
/// Provides SSH command execution using username/password authentication,
/// with connection details supplied per call rather than fixed configuration.
/// </summary>
public class SshService : ISshService
{
    public async Task<ISshSession> ConnectAsync(SshConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        var client = CreateClient(connectionInfo);

        await Task.Run(client.Connect, cancellationToken);

        return new SshSession(client);
    }

    public async Task<SshCommandResult> ExecuteAsync(SshConnectionInfo connectionInfo, string command, CancellationToken cancellationToken = default)
    {
        using var session = await ConnectAsync(connectionInfo, cancellationToken);
        return await session.ExecuteAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<SshCommandResult>> ExecuteManyAsync(SshConnectionInfo connectionInfo, IEnumerable<string> commands, CancellationToken cancellationToken = default)
    {
        using var session = await ConnectAsync(connectionInfo, cancellationToken);

        var results = new List<SshCommandResult>();

        foreach (var command in commands)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await session.ExecuteAsync(command, cancellationToken));
        }

        return results;
    }

    public async Task<bool> TestConnectionAsync(SshConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        try
        {
            using var session = await ConnectAsync(connectionInfo, cancellationToken);
            return session.IsConnected;
        }
        catch
        {
            return false;
        }
    }

    private static SshClient CreateClient(SshConnectionInfo connectionInfo)
    {
        var client = new SshClient(
            connectionInfo.Host,
            connectionInfo.Port,
            connectionInfo.Username,
            connectionInfo.Password);

        client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(connectionInfo.TimeoutInSeconds);

        return client;
    }
}
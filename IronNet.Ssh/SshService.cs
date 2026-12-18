using System.Text;
using IronNet.Core.Interfaces;
using IronNet.Core.Ssh;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Renci.SshNet;

namespace IronNet.Ssh;

/// <summary>
/// Runs commands on remote servers over SSH. Supports private key and
/// password authentication and verifies the server's host key when
/// <see cref="SshConnectionInfo.HostKeyFingerprint"/> is given.
/// </summary>
public class SshService : ISshService
{
    private readonly ILogger<SshService> _logger;

    public SshService() : this(NullLogger<SshService>.Instance) { }

    public SshService(ILogger<SshService> logger) => _logger = logger;

    public async Task<ISshSession> ConnectAsync(SshConnectionInfo connectionInfo, CancellationToken cancellationToken = default)
    {
        var client = CreateClient(connectionInfo);

        try
        {
            await client.ConnectAsync(cancellationToken);
        }
        catch
        {
            client.Dispose();
            throw;
        }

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
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation(exception, "SSH connection test to {Host}:{Port} failed", connectionInfo.Host, connectionInfo.Port);
            return false;
        }
    }

    private SshClient CreateClient(SshConnectionInfo info)
    {
        var methods = new List<AuthenticationMethod>();

        if (!string.IsNullOrWhiteSpace(info.PrivateKey))
        {
            using var keyStream = new MemoryStream(Encoding.UTF8.GetBytes(info.PrivateKey));
            var keyFile = string.IsNullOrEmpty(info.PrivateKeyPassphrase)
                ? new PrivateKeyFile(keyStream)
                : new PrivateKeyFile(keyStream, info.PrivateKeyPassphrase);
            methods.Add(new PrivateKeyAuthenticationMethod(info.Username, keyFile));
        }

        if (!string.IsNullOrEmpty(info.Password))
            methods.Add(new PasswordAuthenticationMethod(info.Username, info.Password));

        if (methods.Count == 0)
            throw new ArgumentException("Either a password or a private key is required.", nameof(info));

        var connection = new ConnectionInfo(info.Host, info.Port, info.Username, methods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(info.TimeoutInSeconds)
        };

        var client = new SshClient(connection);

        client.HostKeyReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(info.HostKeyFingerprint))
            {
                // Kept permissive so existing callers keep working, but loudly:
                // without a fingerprint a man-in-the-middle cannot be detected.
                _logger.LogWarning(
                    "SSH host key of {Host} was not verified (fingerprint SHA256:{Fingerprint}). Set SshConnectionInfo.HostKeyFingerprint.",
                    info.Host, e.FingerPrintSHA256);
                e.CanTrust = true;
                return;
            }

            string expected = info.HostKeyFingerprint.Trim();
            if (expected.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) expected = expected[7..];

            e.CanTrust = string.Equals(expected.TrimEnd('='), e.FingerPrintSHA256.TrimEnd('='), StringComparison.Ordinal);

            if (!e.CanTrust)
                _logger.LogError("SSH host key of {Host} does not match the expected fingerprint; connection refused.", info.Host);
        };

        return client;
    }
}

using IronNet.Core.Options;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using IronNet.Core.Storage;
using Microsoft.Extensions.Options;

namespace IronNet.Storage;

/// <summary>Bound from "IronNet:Services:ClamAv".</summary>
public class ClamAvOptions : IValidatedOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 3310;
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Accept files when clamd cannot be reached. Off by default: an
    /// unreachable scanner rejects uploads instead of letting them in unscanned.
    /// </summary>
    public bool FailOpen { get; set; }

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(Host, "Host")
        .Between(Port, 1, 65535, "Port")
        .AtLeast(TimeoutSeconds, 1, "TimeoutSeconds");
}

/// <summary>
/// Scans files with a clamd daemon over TCP (INSTREAM command), e.g. the
/// official "clamav/clamav" Docker image. Register with AddIronNetClamAv.
/// </summary>
public sealed class ClamAvScanner(IOptions<ClamAvOptions> options) : IFileScanner
{
    private const int ChunkSize = 64 * 1024;

    public async Task<FileScanResult> ScanAsync(Stream content, string fileName, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(settings.Host, settings.Port, timeout.Token);
            await using var stream = client.GetStream();

            await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), timeout.Token);

            byte[] buffer = new byte[ChunkSize];
            byte[] length = new byte[4];
            int read;
            while ((read = await content.ReadAsync(buffer, timeout.Token)) > 0)
            {
                BinaryPrimitives.WriteInt32BigEndian(length, read);
                await stream.WriteAsync(length, timeout.Token);
                await stream.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            }

            BinaryPrimitives.WriteInt32BigEndian(length, 0);
            await stream.WriteAsync(length, timeout.Token);

            using var reply = new MemoryStream();
            await stream.CopyToAsync(reply, timeout.Token);
            return Parse(Encoding.ASCII.GetString(reply.ToArray()));
        }
        catch (Exception exception) when (exception is SocketException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            if (settings.FailOpen) return new FileScanResult(true);
            throw new InvalidOperationException($"The virus scanner at {settings.Host}:{settings.Port} is not reachable.", exception);
        }
    }

    /// <summary>Reads clamd's answer: "stream: OK" or "stream: {Threat} FOUND".</summary>
    public static FileScanResult Parse(string reply)
    {
        reply = reply.TrimEnd('\0', '\n', '\r', ' ');
        if (reply.EndsWith(" OK", StringComparison.Ordinal)) return new FileScanResult(true);
        if (reply.EndsWith(" FOUND", StringComparison.Ordinal))
        {
            string threat = reply[(reply.IndexOf(':') + 1)..^" FOUND".Length].Trim();
            return new FileScanResult(false, threat);
        }
        throw new InvalidOperationException($"Unexpected clamd reply: {reply}");
    }
}

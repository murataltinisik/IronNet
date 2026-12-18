namespace IronNet.Core.Storage;

/// <summary>Result of a malware scan.</summary>
/// <param name="IsClean">False when a threat was found.</param>
/// <param name="Threat">The scanner's name for the threat, e.g. "Eicar-Signature".</param>
public sealed record FileScanResult(bool IsClean, string? Threat = null);

/// <summary>
/// Scans uploaded files (e.g. ClamAV). IStorageService runs every registered
/// scanner after a file was written and deletes the file when one reports a threat.
/// </summary>
public interface IFileScanner
{
    Task<FileScanResult> ScanAsync(Stream content, string fileName, CancellationToken cancellationToken = default);
}

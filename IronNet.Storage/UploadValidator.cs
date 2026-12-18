using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;

namespace IronNet.Storage;

/// <summary>
/// The checks every upload goes through, whatever the store (local disk,
/// S3, Azure): allowed extension, size limit, content signature and virus
/// scanners. Store implementations use it so none of them can skip a check.
/// </summary>
public sealed class UploadValidator(StorageOptions options, IEnumerable<IFileScanner> scanners, ILocalizationService? localization)
{
    private readonly IReadOnlyList<IFileScanner> _scanners = scanners.ToList();

    public StorageOptions Options => options;

    /// <summary>Only letters and digits survive: no dots, slashes or control characters in an extension.</summary>
    public static string SafeExtension(string fileName)
        => new string(Path.GetExtension(fileName).TrimStart('.').Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>A file or folder name without path characters, "." or "..".</summary>
    public static string SafeName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        string cleaned = new string(name.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray());

        // "." and ".." are valid file name characters but address directories.
        return cleaned.Trim().Trim('.');
    }

    public void EnsureExtensionAllowed(string extension)
    {
        bool blocked = options.BlockedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
        bool notAllowed = options.AllowedExtensions.Length > 0
                          && !options.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

        if (blocked || notAllowed)
            throw new FileValidationException(Translate("Exceptions.Storage.ExtensionNotAllowed", "This file type is not allowed.", extension));
    }

    /// <summary>Throws when a seekable stream is already known to be too large.</summary>
    public void EnsureSizeAllowed(long length)
    {
        if (options.MaxFileSizeBytes > 0 && length > options.MaxFileSizeBytes) throw TooLarge();
    }

    /// <summary>
    /// Reads the first bytes and checks them against the extension, before
    /// anything is stored. The bytes are returned: they must be written first.
    /// </summary>
    public async Task<ReadOnlyMemory<byte>> ReadHeaderAsync(Stream source, string extension, CancellationToken cancellationToken)
    {
        byte[] header = new byte[4096];
        int length = await source.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);

        // A file smaller than the buffer is read completely here, so the
        // size limit must be checked here too, not only while copying.
        EnsureSizeAllowed(length);
        CheckSignature(extension, header.AsSpan(0, length));
        return header.AsMemory(0, length);
    }

    public void CheckSignature(string extension, ReadOnlySpan<byte> header)
    {
        if (options.VerifyFileContent && !FileSignatures.Matches(extension, header))
            throw new FileValidationException(Translate("Exceptions.Storage.ContentMismatch", "The file content does not match its type.", extension));
    }

    /// <summary>Writes the header and the rest of the source, enforcing the size limit while reading.</summary>
    public async Task<long> CopyAsync(ReadOnlyMemory<byte> header, Stream source, Stream destination, CancellationToken cancellationToken)
    {
        await destination.WriteAsync(header, cancellationToken);

        byte[] buffer = new byte[81920];
        long total = header.Length;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            // Non-seekable streams (e.g. a request body) only reveal their
            // size while being read, so the limit is enforced here too.
            EnsureSizeAllowed(total);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return total;
    }

    /// <summary>Runs every registered scanner over the file at <paramref name="path"/>.</summary>
    public async Task ScanAsync(string path, string fileName, CancellationToken cancellationToken)
    {
        foreach (var scanner in _scanners)
        {
            await using var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            var result = await scanner.ScanAsync(content, fileName, cancellationToken);
            if (!result.IsClean)
                throw new FileValidationException(Translate("Exceptions.Storage.Infected", "The file was rejected by the virus scanner.", result.Threat ?? string.Empty));
        }
    }

    /// <summary>
    /// Checks the whole upload into a temporary file and returns it opened
    /// for reading (deleted when disposed). Remote stores upload from it: the
    /// content is fully checked and scanned before it leaves the server, and
    /// the SDKs get a seekable stream of known length.
    /// </summary>
    public async Task<FileStream> StageAsync(Stream source, string fileName, string extension, CancellationToken cancellationToken)
    {
        if (source.CanSeek) EnsureSizeAllowed(source.Length - source.Position);
        var header = await ReadHeaderAsync(source, extension, cancellationToken);

        string path = Path.Combine(Path.GetTempPath(), "ironnet-upload-" + Guid.NewGuid().ToString("N"));
        try
        {
            await using (var temp = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await CopyAsync(header, source, temp, cancellationToken);

            await ScanAsync(path, fileName, cancellationToken);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    public FileValidationException TooLarge()
        => new(Translate("Exceptions.Storage.FileTooLarge", "The file is too large.", options.MaxFileSizeBytes / 1024 / 1024));

    private string Translate(string key, string fallback, params object[] args)
    {
        string? text = localization?.Translate(key, args);
        return string.IsNullOrEmpty(text) || text == key ? fallback : text;
    }
}

using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;
using Microsoft.Extensions.Options;

namespace IronNet.Storage;

/// <summary>
/// Local disk implementation of <see cref="IStorageService"/>. Every path —
/// on save and on read/delete/exists — is resolved and checked to stay under
/// <see cref="StorageOptions.RootPath"/>, so a file location coming from a
/// request ("../../appsettings.json") can never reach other files.
/// </summary>
public class StorageService : IStorageService
{
    private readonly string _rootPath;
    private readonly StorageOptions _options;
    private readonly ILocalizationService? _localizationService;
    private readonly IReadOnlyList<IFileScanner> _scanners = [];

    public StorageService(IOptions<StorageOptions> options) : this(options, null) { }

    /// <summary>
    /// The constructor DI uses: optional services (localization, virus
    /// scanners) are taken when registered.
    /// </summary>
    public StorageService(IOptions<StorageOptions> options, IServiceProvider services, IEnumerable<IFileScanner> scanners)
        : this(options, services.GetService(typeof(ILocalizationService)) as ILocalizationService)
    {
        _scanners = scanners.ToList();
    }

    public StorageService(IOptions<StorageOptions> options, ILocalizationService? localizationService)
    {
        _options = options.Value;
        _localizationService = localizationService;

        // Trailing separator: "uploads2" must not count as inside "uploads".
        _rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_options.RootPath)) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(_rootPath);
    }

    public async Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)
    {
        string extension = SanitizeExtension(Path.GetExtension(fileName));
        EnsureExtensionAllowed(extension);

        if (_options.MaxFileSizeBytes > 0 && fileStream.CanSeek && fileStream.Length - fileStream.Position > _options.MaxFileSizeBytes)
            throw TooLarge();

        string safeNewFileName = SanitizeFileName(newFileName);
        if (string.IsNullOrEmpty(safeNewFileName))
            safeNewFileName = Guid.NewGuid().ToString("N");

        string safeSubFolder = string.IsNullOrWhiteSpace(subFolder) ? string.Empty : SanitizeFileName(subFolder);

        string targetDirectory = string.IsNullOrEmpty(safeSubFolder)
            ? _rootPath
            : Path.Combine(_rootPath, safeSubFolder);

        EnsureWithinRoot(targetDirectory + Path.DirectorySeparatorChar);
        Directory.CreateDirectory(targetDirectory);

        string finalFileName = extension.Length == 0
            ? safeNewFileName
            : _options.IsSaveWithExtension
                ? $"{safeNewFileName}.{extension}"
                : $"{safeNewFileName}__{extension}";

        string fullPath = EnsureWithinRoot(Path.Combine(targetDirectory, finalFileName));

        // The first bytes decide whether the content matches the extension;
        // they are checked before anything is written to disk.
        byte[] header = new byte[4096];
        int headerLength = await fileStream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        // A file smaller than the header buffer is read completely here, so
        // the size limit must be checked here too, not only while copying.
        if (_options.MaxFileSizeBytes > 0 && headerLength > _options.MaxFileSizeBytes)
            throw TooLarge();
        if (_options.VerifyFileContent && !FileSignatures.Matches(extension, header.AsSpan(0, headerLength)))
            throw new FileValidationException(Translate("Exceptions.Storage.ContentMismatch", "The file content does not match its type.", extension));

        try
        {
            await using (var destination = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await destination.WriteAsync(header.AsMemory(0, headerLength), cancellationToken);
                await CopyWithLimitAsync(fileStream, destination, headerLength, cancellationToken);
            }

            await ScanAsync(fullPath, fileName, cancellationToken);
        }
        catch
        {
            // Never leave a half-written, oversized or infected file behind.
            File.Delete(fullPath);
            throw;
        }

        return new FileResult
        {
            FileName = fileName,
            NewFileName = finalFileName,
            FileExtension = extension,
            FileLocation = fullPath,
            RelativePath = Path.GetRelativePath(_rootPath, fullPath).Replace('\\', '/'),
            FileSize = new FileInfo(fullPath).Length
        };
    }

    /// <summary>Opens a stored file for reading. Accepts a RelativePath or the legacy absolute FileLocation.</summary>
    public Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        string? resolvedLocation = ResolvePhysicalPath(fileLocation);
        if (resolvedLocation is null || !File.Exists(resolvedLocation))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(resolvedLocation, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        string? resolvedLocation = ResolvePhysicalPath(fileLocation);
        if (resolvedLocation is not null && File.Exists(resolvedLocation))
        {
            File.Delete(resolvedLocation);
        }

        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        string? resolvedLocation = ResolvePhysicalPath(fileLocation);
        return Task.FromResult(resolvedLocation is not null && File.Exists(resolvedLocation));
    }

    /// <summary>
    /// Maps a stored location to a physical path under the root, or null when
    /// it points outside the root (treated as "file does not exist", so a
    /// probe cannot even learn whether a file elsewhere exists).
    /// </summary>
    private string? ResolvePhysicalPath(string fileLocation)
    {
        if (string.IsNullOrWhiteSpace(fileLocation)) return null;

        string location = _options.IsSaveWithExtension ? fileLocation : MaskExtension(fileLocation);
        string combined = Path.IsPathRooted(location) ? location : Path.Combine(_rootPath, location);
        string fullPath = Path.GetFullPath(combined);

        return IsWithinRoot(fullPath) ? fullPath : null;
    }

    private async Task ScanAsync(string fullPath, string fileName, CancellationToken cancellationToken)
    {
        foreach (var scanner in _scanners)
        {
            await using var content = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            var result = await scanner.ScanAsync(content, fileName, cancellationToken);
            if (!result.IsClean)
                throw new FileValidationException(Translate("Exceptions.Storage.Infected", "The file was rejected by the virus scanner.", result.Threat ?? string.Empty));
        }
    }

    private async Task CopyWithLimitAsync(Stream source, Stream destination, long alreadyWritten, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[81920];
        long total = alreadyWritten;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            total += read;
            // Non-seekable streams (e.g. a request body) only reveal their
            // size while being read, so the limit is enforced here too.
            if (_options.MaxFileSizeBytes > 0 && total > _options.MaxFileSizeBytes)
                throw TooLarge();

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    private void EnsureExtensionAllowed(string extension)
    {
        bool blocked = _options.BlockedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
        bool notAllowed = _options.AllowedExtensions.Length > 0
                          && !_options.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

        if (blocked || notAllowed)
            throw new FileValidationException(Translate("Exceptions.Storage.ExtensionNotAllowed", "This file type is not allowed.", extension));
    }

    private FileValidationException TooLarge()
        => new(Translate("Exceptions.Storage.FileTooLarge", "The file is too large.", _options.MaxFileSizeBytes / 1024 / 1024));

    private string Translate(string key, string fallback, params object[] args)
    {
        string? text = _localizationService?.Translate(key, args);
        return string.IsNullOrEmpty(text) || text == key ? fallback : text;
    }

    private static string MaskExtension(string fileLocation)
    {
        string extension = Path.GetExtension(fileLocation);

        if (string.IsNullOrEmpty(extension))
        {
            return fileLocation;
        }

        string withoutExtension = fileLocation[..^extension.Length];
        return $"{withoutExtension}__{extension.TrimStart('.')}";
    }

    /// <summary>Only letters and digits survive: no dots, slashes or control characters in an extension.</summary>
    private static string SanitizeExtension(string extension)
        => new string(extension.TrimStart('.').Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static string SanitizeFileName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        string cleaned = new string(name.Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\').ToArray());

        // "." and ".." are valid file name characters but address directories.
        return cleaned.Trim().Trim('.');
    }

    private bool IsWithinRoot(string fullPath)
        => fullPath.StartsWith(_rootPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private string EnsureWithinRoot(string fullPath)
    {
        string resolvedFullPath = Path.GetFullPath(fullPath);

        if (!IsWithinRoot(resolvedFullPath))
        {
            throw new UnauthorizedAccessException("Resolved file path escapes the configured storage root.");
        }

        return resolvedFullPath;
    }
}

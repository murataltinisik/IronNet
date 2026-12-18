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
    private readonly UploadValidator _validator;

    public StorageService(IOptions<StorageOptions> options) : this(options, null) { }

    /// <summary>
    /// The constructor DI uses: optional services (localization, virus
    /// scanners) are taken when registered.
    /// </summary>
    public StorageService(IOptions<StorageOptions> options, IServiceProvider services, IEnumerable<IFileScanner> scanners)
        : this(options, services.GetService(typeof(ILocalizationService)) as ILocalizationService, scanners)
    {
    }

    public StorageService(IOptions<StorageOptions> options, ILocalizationService? localizationService)
        : this(options, localizationService, []) { }

    private StorageService(IOptions<StorageOptions> options, ILocalizationService? localizationService, IEnumerable<IFileScanner> scanners)
    {
        _options = options.Value;
        _validator = new UploadValidator(_options, scanners, localizationService);

        // Trailing separator: "uploads2" must not count as inside "uploads".
        _rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_options.RootPath)) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(_rootPath);
    }

    public async Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)
    {
        string extension = UploadValidator.SafeExtension(fileName);
        _validator.EnsureExtensionAllowed(extension);

        if (fileStream.CanSeek) _validator.EnsureSizeAllowed(fileStream.Length - fileStream.Position);

        string safeNewFileName = UploadValidator.SafeName(newFileName);
        if (string.IsNullOrEmpty(safeNewFileName))
            safeNewFileName = Guid.NewGuid().ToString("N");

        string safeSubFolder = string.IsNullOrWhiteSpace(subFolder) ? string.Empty : UploadValidator.SafeName(subFolder);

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
        var header = await _validator.ReadHeaderAsync(fileStream, extension, cancellationToken);

        try
        {
            await using (var destination = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await _validator.CopyAsync(header, fileStream, destination, cancellationToken);

            await _validator.ScanAsync(fullPath, fileName, cancellationToken);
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

using IronNet.Core.Interfaces;
using IronNet.Core.Storage;
using Microsoft.Extensions.Options;

namespace IronNet.Storage;

/// <summary>
/// Provides local disk-based file storage under a single configured
/// root directory, with optional subfolder organization. No external
/// cloud dependency is involved.
/// </summary>
public class StorageService : IStorageService
{
    private readonly string _rootPath;
    private readonly bool _isSaveWithExtension;

    public StorageService(IOptions<StorageOptions> options)
    {
        _rootPath = Path.GetFullPath(options.Value.RootPath);
        _isSaveWithExtension = options.Value.IsSaveWithExtension;
        Directory.CreateDirectory(_rootPath);
    }

    public async Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)
    {
        // Sanitize both the subfolder and the file name to prevent path
        // traversal (e.g. "../../etc/passwd") from escaping the root path.
        string safeNewFileName = SanitizeFileName(newFileName);
        string safeSubFolder = string.IsNullOrWhiteSpace(subFolder) ? string.Empty : SanitizeFileName(subFolder);

        string targetDirectory = string.IsNullOrEmpty(safeSubFolder)
            ? _rootPath
            : Path.Combine(_rootPath, safeSubFolder);

        Directory.CreateDirectory(targetDirectory);

        string extension = Path.GetExtension(fileName).TrimStart('.');

        string finalFileName = _isSaveWithExtension
            ? $"{safeNewFileName}.{extension}"
            : $"{safeNewFileName}__{extension}";

        string fullPath = Path.Combine(targetDirectory, finalFileName);

        // Defense in depth: verify the resolved path still falls under the
        // root directory, in case sanitization was somehow bypassed.
        EnsureWithinRoot(fullPath);

        await using (var destination = new FileStream(fullPath, FileMode.Create, FileAccess.Write))
        {
            await fileStream.CopyToAsync(destination, cancellationToken);
        }

        return new FileResult
        {
            FileName = fileName,
            NewFileName = finalFileName,
            FileExtension = extension,
            FileLocation = fullPath,
            FileSize = new FileInfo(fullPath).Length
        };
    }

    public Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        string resolvedLocation = ResolvePhysicalPath(fileLocation);

        if (!File.Exists(resolvedLocation))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(resolvedLocation, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        string resolvedLocation = ResolvePhysicalPath(fileLocation);

        if (File.Exists(resolvedLocation))
        {
            File.Delete(resolvedLocation);
        }

        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        string resolvedLocation = ResolvePhysicalPath(fileLocation);
        return Task.FromResult(File.Exists(resolvedLocation));
    }

    /// <summary>
    /// Resolves a caller-provided path (always expressed with the real
    /// extension) into its actual on-disk form, applying extension
    /// masking translation when enabled.
    /// </summary>
    private string ResolvePhysicalPath(string fileLocation)
        => _isSaveWithExtension ? fileLocation : MaskExtension(fileLocation);

    /// <summary>
    /// Converts a path with a real extension (e.g. "file.pdf") into its
    /// masked on-disk form (e.g. "file__pdf"), matching how SaveAsync stores
    /// files when extension masking is enabled.
    /// </summary>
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

    /// <summary>
    /// Strips path separators and parent-directory references from a
    /// caller-provided name, preventing path traversal attacks from
    /// escaping the configured root directory.
    /// </summary>
    private static string SanitizeFileName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        string cleaned = new string(name.Where(c => !invalidChars.Contains(c)).ToArray());

        // Path.GetInvalidFileNameChars() doesn't include '/' or '\' on
        // some platforms, so strip them explicitly as an extra safeguard.
        cleaned = cleaned.Replace("/", string.Empty).Replace("\\", string.Empty);

        return cleaned;
    }

    /// <summary>
    /// Throws if the resolved path falls outside the configured root
    /// directory, guarding against any traversal that slipped past sanitization.
    /// </summary>
    private void EnsureWithinRoot(string fullPath)
    {
        string resolvedFullPath = Path.GetFullPath(fullPath);

        if (!resolvedFullPath.StartsWith(_rootPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Resolved file path escapes the configured storage root.");
        }
    }
}
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;

namespace IronNet.Storage;

/// <summary>
/// Base for object stores (S3, Azure Blob): builds safe keys
/// ("{subFolder}/{name}.{ext}"), runs every upload through
/// <see cref="UploadValidator"/> before it leaves the server, and confirms
/// direct browser uploads. Implementations only move bytes.
/// </summary>
public abstract class RemoteStorageService(UploadValidator validator, string? keyPrefix) : IStorageService
{
    // A short list on purpose: no ASP.NET dependency, and unknown types are
    // served as downloads (octet-stream) rather than rendered by the browser.
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["png"] = "image/png", ["jpg"] = "image/jpeg", ["jpeg"] = "image/jpeg", ["gif"] = "image/gif",
        ["webp"] = "image/webp", ["bmp"] = "image/bmp", ["ico"] = "image/x-icon", ["tif"] = "image/tiff", ["tiff"] = "image/tiff",
        ["pdf"] = "application/pdf", ["zip"] = "application/zip", ["gz"] = "application/gzip", ["7z"] = "application/x-7z-compressed",
        ["docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ["xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ["pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ["doc"] = "application/msword", ["xls"] = "application/vnd.ms-excel", ["ppt"] = "application/vnd.ms-powerpoint",
        ["txt"] = "text/plain", ["csv"] = "text/csv", ["json"] = "application/json",
        ["mp3"] = "audio/mpeg", ["wav"] = "audio/wav", ["m4a"] = "audio/mp4", ["mp4"] = "video/mp4", ["mov"] = "video/quicktime", ["webm"] = "video/webm",
    };

    protected UploadValidator Validator => validator;

    /// <summary>Stores <paramref name="content"/> (seekable, checked) under <paramref name="key"/>.</summary>
    protected abstract Task UploadAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>Opens the object, or null when it does not exist.</summary>
    protected abstract Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken);

    /// <summary>The object's size, or null when it does not exist.</summary>
    protected abstract Task<long?> SizeAsync(string key, CancellationToken cancellationToken);

    protected abstract Task RemoveAsync(string key, CancellationToken cancellationToken);

    protected abstract Task<string?> DownloadUrlAsync(string key, TimeSpan expiresIn, string? downloadName, CancellationToken cancellationToken);

    protected abstract Task<UploadTarget?> UploadUrlAsync(string key, string contentType, TimeSpan expiresIn, CancellationToken cancellationToken);

    public async Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)
    {
        string extension = UploadValidator.SafeExtension(fileName);
        validator.EnsureExtensionAllowed(extension);
        string key = BuildKey(newFileName, subFolder, extension);

        await using var staged = await validator.StageAsync(fileStream, fileName, extension, cancellationToken);
        long size = staged.Length;
        await UploadAsync(key, staged, ContentTypeOf(extension), cancellationToken);

        return Result(fileName, key, extension, size);
    }

    public async Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default)
        => KeyOf(fileLocation) is { } key ? await OpenAsync(key, cancellationToken) : null;

    public async Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default)
    {
        if (KeyOf(fileLocation) is { } key) await RemoveAsync(key, cancellationToken);
    }

    public async Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default)
        => KeyOf(fileLocation) is { } key && await SizeAsync(key, cancellationToken) is not null;

    public async Task<string?> GetUrlAsync(string fileLocation, TimeSpan expiresIn, string? downloadName = null, CancellationToken cancellationToken = default)
        => KeyOf(fileLocation) is { } key ? await DownloadUrlAsync(key, expiresIn, downloadName, cancellationToken) : null;

    public async Task<UploadTarget?> CreateUploadAsync(string fileName, string newFileName, string? subFolder, TimeSpan expiresIn, CancellationToken cancellationToken = default)
    {
        string extension = UploadValidator.SafeExtension(fileName);
        validator.EnsureExtensionAllowed(extension);
        return await UploadUrlAsync(BuildKey(newFileName, subFolder, extension), ContentTypeOf(extension), expiresIn, cancellationToken);
    }

    public async Task<FileResult> ConfirmUploadAsync(string fileLocation, string fileName, CancellationToken cancellationToken = default)
    {
        string key = KeyOf(fileLocation) ?? throw new FileValidationException("Invalid file location.");
        string extension = UploadValidator.SafeExtension(key);

        try
        {
            validator.EnsureExtensionAllowed(extension);
            long size = await SizeAsync(key, cancellationToken) ?? throw new NotFoundException("The uploaded file was not found.");
            validator.EnsureSizeAllowed(size);

            await using var content = await OpenAsync(key, cancellationToken) ?? throw new NotFoundException("The uploaded file was not found.");
            await using var staged = await validator.StageAsync(content, fileName, extension, cancellationToken);
            return Result(fileName, key, extension, staged.Length);
        }
        catch (FileValidationException)
        {
            await RemoveAsync(key, cancellationToken);
            throw;
        }
    }

    /// <summary>"{prefix}/{subFolder}/{name}.{ext}" with every part sanitized.</summary>
    protected string BuildKey(string newFileName, string? subFolder, string extension)
    {
        string name = UploadValidator.SafeName(newFileName);
        if (name.Length == 0) name = Guid.NewGuid().ToString("N");
        if (extension.Length > 0) name = $"{name}.{extension}";

        string folder = string.IsNullOrWhiteSpace(subFolder) ? string.Empty : UploadValidator.SafeName(subFolder);
        return string.Join('/', new[] { Prefix, folder, name }.Where(p => p.Length > 0));
    }

    /// <summary>
    /// The key of a stored location: it must lie under the configured prefix
    /// and contain no "." / ".." segments, so a location from a request
    /// cannot reach other objects of the bucket.
    /// </summary>
    protected string? KeyOf(string fileLocation)
    {
        if (string.IsNullOrWhiteSpace(fileLocation)) return null;
        string key = fileLocation.Replace('\\', '/').TrimStart('/');
        if (key.Split('/').Any(segment => segment is "" or "." or "..")) return null;
        if (Prefix.Length > 0 && !key.StartsWith(Prefix + "/", StringComparison.Ordinal)) return null;
        return key;
    }

    private string Prefix => (keyPrefix ?? string.Empty).Trim('/');

    protected static string ContentTypeOf(string extension)
        => ContentTypes.GetValueOrDefault(extension, "application/octet-stream");

    private static FileResult Result(string fileName, string key, string extension, long size) => new()
    {
        FileName = fileName,
        NewFileName = key[(key.LastIndexOf('/') + 1)..],
        FileExtension = extension,
        FileLocation = key,
        RelativePath = key,
        FileSize = size
    };
}

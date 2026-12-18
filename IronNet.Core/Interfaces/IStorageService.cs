using IronNet.Core.Storage;

namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for saving, retrieving, and managing files on
/// local disk storage. This service works purely with the local file
/// system — no external cloud dependency (e.g. Azure Blob, S3) is involved.
/// </summary>
public interface IStorageService
{
    /// <summary>
    /// Saves the given file stream to storage under the specified new name.
    /// </summary>
    /// <param name="fileStream">The file content to save.</param>
    /// <param name="fileName">
    /// The original file name, used to derive the file extension.
    /// </param>
    /// <param name="newFileName">
    /// The name to save the file as (without extension), typically a
    /// generated unique name to avoid collisions with existing files.
    /// </param>
    /// <param name="subFolder">
    /// Optional folder under the storage root (one level, sanitized), e.g. "avatars".
    /// </param>
    /// <param name="cancellationToken">A token to cancel the save operation.</param>
    /// <returns>
    /// A <see cref="FileResult"/> containing metadata about the saved file,
    /// including its final location on disk.
    /// </returns>
    Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the content of the file at the given location as a stream.
    /// </summary>
    /// <param name="fileLocation">
    /// The path of the file to retrieve, as previously returned in a
    /// <see cref="FileResult"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the retrieval operation.</param>
    /// <returns>
    /// A readable <see cref="Stream"/> containing the file's content, or
    /// <c>null</c> if no file exists at the given location. Callers are
    /// responsible for disposing the returned stream.
    /// </returns>
    Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the file at the given location, if it exists. Does not
    /// throw if the file is already missing.
    /// </summary>
    /// <param name="fileLocation">The path of the file to delete.</param>
    /// <param name="cancellationToken">A token to cancel the delete operation.</param>
    Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether a file exists at the given location.
    /// </summary>
    /// <param name="fileLocation">The path of the file to check.</param>
    /// <param name="cancellationToken">A token to cancel the check operation.</param>
    Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default);

    /// <summary>
    /// A time-limited link to download the file directly from the store
    /// (S3 presigned GET, Azure SAS). Null for stores without such links (the
    /// local disk store: serve the file through the API or static files).
    /// </summary>
    /// <param name="fileLocation">The stored location (FileResult.FileLocation).</param>
    /// <param name="expiresIn">How long the link works.</param>
    /// <param name="downloadName">When set, the browser saves the file under this name.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    Task<string?> GetUrlAsync(string fileLocation, TimeSpan expiresIn, string? downloadName = null, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    /// <summary>
    /// A URL for uploading one file directly from the browser; null when the
    /// store does not support it. Size and content are checked afterwards by
    /// <see cref="ConfirmUploadAsync"/>, so call it before using the file.
    /// </summary>
    Task<UploadTarget?> CreateUploadAsync(string fileName, string newFileName, string? subFolder, TimeSpan expiresIn, CancellationToken cancellationToken = default)
        => Task.FromResult<UploadTarget?>(null);

    /// <summary>
    /// Runs the upload checks (extension, size, content signature, virus
    /// scanners) on a file uploaded through <see cref="CreateUploadAsync"/>.
    /// A file that fails them is deleted and FileValidationException thrown.
    /// </summary>
    Task<FileResult> ConfirmUploadAsync(string fileLocation, string fileName, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{GetType().Name} does not support direct uploads.");
}

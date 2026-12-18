namespace IronNet.Core.Storage;

/// <summary>
/// A short-lived URL the browser can upload one file to directly (S3
/// presigned PUT, Azure SAS), so large files do not pass through the API.
/// After the upload the client reports <see cref="FileLocation"/> and the
/// API calls IStorageService.ConfirmUploadAsync, which runs the same checks
/// as a normal upload and deletes the file if it fails them.
/// </summary>
/// <param name="Url">Where to send the file.</param>
/// <param name="Method">HTTP method, "PUT".</param>
/// <param name="Headers">Headers the request must carry exactly (content type, blob type…).</param>
/// <param name="FileLocation">The key the file will have; store it with the entity after confirming.</param>
/// <param name="ExpiresAt">The URL stops working after this moment.</param>
public sealed record UploadTarget(string Url, string Method, IReadOnlyDictionary<string, string> Headers, string FileLocation, DateTimeOffset ExpiresAt);

namespace IronNet.Core.Storage;

/// <summary>
/// Represents the result of a file save operation, containing metadata
/// about the stored file.
/// </summary>
public class FileResult
{
    public long FileSize { get; set; }

    /// <summary>The original file name sent by the client (display only, never used as a path).</summary>
    public string FileName { get; set; } = string.Empty;

    public string FileExtension { get; set; } = string.Empty;

    /// <summary>
    /// Absolute physical path on this server. Kept for backward compatibility;
    /// prefer storing <see cref="RelativePath"/>, which survives moving the
    /// application or changing StorageOptions.RootPath.
    /// </summary>
    public string FileLocation { get; set; } = string.Empty;

    /// <summary>
    /// Path relative to the storage root, with forward slashes
    /// (e.g. "avatars/3f2c.png"). Store this in the database and pass it back
    /// to Get/Delete/Exists.
    /// </summary>
    public string RelativePath { get; set; } = string.Empty;

    public string NewFileName { get; set; } = string.Empty;
}

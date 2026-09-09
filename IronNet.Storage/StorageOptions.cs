namespace IronNet.Storage;

/// <summary>
/// Configuration options for <see cref="StorageService"/>, bound from
/// the consuming application's configuration (e.g. appsettings.json).
/// </summary>
public class StorageOptions
{
    /// <summary>
    /// The root directory on disk where all files are saved. Can be
    /// absolute (e.g. "/var/app/uploads") or relative to the application's
    /// working directory (e.g. "wwwroot/uploads"). Subfolders passed to
    /// <see cref="StorageService.SaveAsync"/> are created underneath this path.
    /// </summary>
    public string RootPath { get; set; } = "wwwroot/uploads";
    
    /// <summary>
    /// When <c>true</c>, files are saved with their real extension
    /// (e.g. "file.pdf"). When <c>false</c>, the extension separator
    /// is replaced with a non-standard delimiter (e.g. "file__pdf"),
    /// preventing the file system or a web server from recognizing and
    /// directly executing/serving the file by its true type — an extra
    /// layer of defense against uploaded files being run as scripts.
    /// </summary>
    public bool IsSaveWithExtension { get; set; } = true;
}
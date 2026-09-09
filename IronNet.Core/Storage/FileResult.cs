namespace IronNet.Core.Storage;

/// <summary>
/// Represents the result of a file save operation, containing metadata
/// about the stored file.
/// </summary>
public class FileResult
{
    public long FileSize { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileExtension { get; set; } = string.Empty;
    public string FileLocation { get; set; } = string.Empty;
    public string NewFileName { get; set; } = string.Empty;
}
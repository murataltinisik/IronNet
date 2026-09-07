namespace IronNet.Core.Mail;

/// <summary>
/// Represents a single file attachment for an outgoing email.
/// </summary>
public class SmtpMailAttachment
{
    public string FileName { get; set; } = string.Empty;

    /// <summary>The raw file content.</summary>
    public byte[] Content { get; set; } = [];

    /// <summary>
    /// The MIME content type of the attachment (e.g. "application/pdf",
    /// "image/png"). Defaults to a generic binary type if not specified.
    /// </summary>
    public string ContentType { get; set; } = "application/octet-stream";
}
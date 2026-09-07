namespace IronNet.Core.Mail;

/// <summary>
/// Represents the outcome of a bulk mail send operation, reporting
/// how many recipients succeeded and which ones failed, if any.
/// </summary>
public class BulkSmtpMailResult
{
    public int TotalRecipients { get; set; }
    public int SuccessCount { get; set; }
    public List<BulkSmtpMailFailure> Failures { get; set; } = [];
}
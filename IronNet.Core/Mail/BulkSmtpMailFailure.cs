namespace IronNet.Core.Mail;

/// <summary>
/// Represents a single recipient's failure during a bulk mail operation.
/// </summary>
public class BulkSmtpMailFailure
{
    public string Recipient { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
}
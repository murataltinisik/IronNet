namespace IronNet.Middleware.Common;

public class ExceptionHandlingOptions
{
    public bool NotifyOnUnhandledException { get; set; } = true;
    public string AlertRecipientEmail { get; set; } = string.Empty;
    public string ApplicationName { get; set; } = "Application";
}
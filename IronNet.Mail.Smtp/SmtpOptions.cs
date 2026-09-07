namespace IronNet.Mail.Smtp;

/// <summary>
/// Configuration options for <see cref="SmtpMailService"/>, bound from
/// the consuming application's configuration (e.g. appsettings.json).
/// </summary>
public class SmtpOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;
    public bool UseSsl { get; set; } = true;
}
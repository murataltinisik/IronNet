namespace IronNet.Mail.Smtp;

/// <summary>Bound from "IronNet:Services:Mail".</summary>
public class SmtpOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;

    /// <summary>Leave empty for relays that accept mail without authentication.</summary>
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;

    /// <summary>
    /// Encrypt the connection. Port 465 uses implicit TLS (SslOnConnect),
    /// any other port upgrades with STARTTLS. false = plain text (local test
    /// servers such as Mailpit only).
    /// </summary>
    public bool UseSsl { get; set; } = true;

    /// <summary>Network timeout for connect/send, in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 30;
}

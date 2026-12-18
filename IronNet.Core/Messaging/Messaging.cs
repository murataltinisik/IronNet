namespace IronNet.Core.Messaging;

public sealed record SmsMessage(string To, string Text);

/// <param name="MessageId">The provider's id of the message (job id, SID).</param>
public sealed record SmsResult(string? MessageId);

/// <summary>Sends text messages. Throws <see cref="MessagingException"/> when the provider refuses, so a job can retry.</summary>
public interface ISmsSender
{
    Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken = default);
}

public sealed class PushMessage
{
    /// <summary>Device registration tokens.</summary>
    public IReadOnlyList<string> Tokens { get; init; } = [];
    public string Title { get; init; } = string.Empty;
    public string? Body { get; init; }
    /// <summary>Delivered to the app with the notification (all values strings, as FCM requires).</summary>
    public IReadOnlyDictionary<string, string> Data { get; init; } = new Dictionary<string, string>();
    /// <summary>Opened when the notification is clicked (web push).</summary>
    public string? Link { get; init; }
}

/// <param name="Sent">Tokens the message was accepted for.</param>
/// <param name="InvalidTokens">Uninstalled apps or expired tokens: remove them from the user.</param>
public sealed record PushResult(int Sent, IReadOnlyList<string> InvalidTokens);

/// <summary>Sends push notifications. Throws <see cref="MessagingException"/> when nothing could be sent for a reason other than dead tokens.</summary>
public interface IPushSender
{
    Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken = default);
}

public class MessagingException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Phone numbers as providers want them.</summary>
public static class PhoneNumbers
{
    /// <summary>
    /// E.164 ("+905321234567"). National numbers get <paramref name="countryCode"/>:
    /// "0532 123 45 67", "532-123-4567" and "905321234567" all become "+905321234567".
    /// </summary>
    public static string ToE164(string number, string countryCode = "90")
    {
        string trimmed = number.Trim();
        string digits = new(trimmed.Where(char.IsDigit).ToArray());
        if (digits.Length < 7) throw new ArgumentException($"'{number}' is not a phone number.", nameof(number));

        if (trimmed.StartsWith('+')) return "+" + digits;
        if (digits.StartsWith("00")) return "+" + digits[2..];
        if (digits.StartsWith(countryCode) && digits.Length > 10) return "+" + digits;
        return "+" + countryCode + digits.TrimStart('0');
    }

    /// <summary>National number without the trunk 0 ("5321234567"), as Turkish SMS gateways expect.</summary>
    public static string ToNational(string number, string countryCode = "90")
    {
        string e164 = ToE164(number, countryCode);
        return e164.StartsWith("+" + countryCode) ? e164[(countryCode.Length + 1)..] : e164.TrimStart('+');
    }
}

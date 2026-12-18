using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Core.Messaging;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Messaging;

/// <summary>Bound from "IronNet:Services:Sms:Netgsm".</summary>
public class NetgsmOptions : IValidatedOptions
{
    /// <summary>Subscriber number (usercode).</summary>
    public string UserCode { get; set; } = string.Empty;
    /// <summary>The API sub-user's password.</summary>
    public string Password { get; set; } = string.Empty;
    /// <summary>Approved sender name (başlık).</summary>
    public string Header { get; set; } = string.Empty;
    /// <summary>"11" commercial messages are filtered by İYS consent ("" for informational messages).</summary>
    public string IysFilter { get; set; } = string.Empty;
    public string Endpoint { get; set; } = "https://api.netgsm.com.tr/sms/rest/v2/send";

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(UserCode, "UserCode").Required(Password, "Password").Required(Header, "Header").Required(Endpoint, "Endpoint");
}

/// <summary>Netgsm REST v2. Turkish characters are sent with the "TR" encoding.</summary>
public sealed class NetgsmSmsSender(HttpClient http, IOptions<NetgsmOptions> options) : ISmsSender
{
    public async Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, o.Endpoint)
        {
            Content = JsonContent.Create(new
            {
                msgheader = o.Header,
                encoding = "TR",
                iysfilter = o.IysFilter,
                messages = new[] { new { msg = message.Text, no = PhoneNumbers.ToNational(message.To) } }
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{o.UserCode}:{o.Password}")));

        using var json = await Sms.SendAsync(http, request, "Netgsm", cancellationToken);
        string? code = Sms.String(json.RootElement, "code");
        // "00": queued. Anything else is an error code (30: credentials, 40: header, 50: İYS…).
        if (code != "00") throw new MessagingException($"Netgsm refused the message (code {code ?? "?"}: {Sms.String(json.RootElement, "description")}).");
        return new SmsResult(Sms.String(json.RootElement, "jobid"));
    }
}

/// <summary>Bound from "IronNet:Services:Sms:IletiMerkezi".</summary>
public class IletiMerkeziOptions : IValidatedOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string ApiSecret { get; set; } = string.Empty;
    public string Sender { get; set; } = string.Empty;
    /// <summary>Commercial messages: true, with <see cref="IysList"/> ("BIREYSEL" or "TACIR").</summary>
    public bool Iys { get; set; }
    public string IysList { get; set; } = "BIREYSEL";
    public string Endpoint { get; set; } = "https://api.iletimerkezi.com/v1/send-sms/json";

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(ApiKey, "ApiKey").Required(ApiSecret, "ApiSecret").Required(Sender, "Sender").Required(Endpoint, "Endpoint");
}

/// <summary>İleti Merkezi JSON API; the request is authenticated with HMAC-SHA256(key, secret).</summary>
public sealed class IletiMerkeziSmsSender(HttpClient http, IOptions<IletiMerkeziOptions> options) : ISmsSender
{
    public async Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        string hash = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(o.ApiSecret), Encoding.UTF8.GetBytes(o.ApiKey))).ToLowerInvariant();

        using var request = new HttpRequestMessage(HttpMethod.Post, o.Endpoint)
        {
            Content = JsonContent.Create(new
            {
                request = new
                {
                    authentication = new { key = o.ApiKey, hash },
                    order = new
                    {
                        sender = o.Sender,
                        sendDateTime = Array.Empty<string>(),
                        iys = o.Iys ? "1" : "0",
                        iysList = o.IysList,
                        // "receipents" is the API's spelling.
                        message = new { text = message.Text, receipents = new { number = new[] { PhoneNumbers.ToNational(message.To) } } }
                    }
                }
            })
        };

        using var json = await Sms.SendAsync(http, request, "İleti Merkezi", cancellationToken);
        var response = json.RootElement.TryGetProperty("response", out var r) ? r : default;
        string? code = response.ValueKind == JsonValueKind.Object && response.TryGetProperty("status", out var s) ? Sms.String(s, "code") : null;
        if (code != "200")
            throw new MessagingException($"İleti Merkezi refused the message (code {code ?? "?"}).");
        return new SmsResult(response.TryGetProperty("order", out var order) ? Sms.String(order, "id") : null);
    }
}

/// <summary>Bound from "IronNet:Services:Sms:Twilio".</summary>
public class TwilioOptions : IValidatedOptions
{
    public string AccountSid { get; set; } = string.Empty;
    public string AuthToken { get; set; } = string.Empty;
    /// <summary>A Twilio number in E.164, or leave empty and set <see cref="MessagingServiceSid"/>.</summary>
    public string? From { get; set; }
    public string? MessagingServiceSid { get; set; }

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(AccountSid, "AccountSid").Required(AuthToken, "AuthToken")
        .When(string.IsNullOrWhiteSpace(From) && string.IsNullOrWhiteSpace(MessagingServiceSid), "From or MessagingServiceSid is required.");
}

public sealed class TwilioSmsSender(HttpClient http, IOptions<TwilioOptions> options) : ISmsSender
{
    public async Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        var form = new Dictionary<string, string> { ["To"] = PhoneNumbers.ToE164(message.To), ["Body"] = message.Text };
        if (!string.IsNullOrWhiteSpace(o.MessagingServiceSid)) form["MessagingServiceSid"] = o.MessagingServiceSid;
        else form["From"] = o.From!;

        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.twilio.com/2010-04-01/Accounts/{Uri.EscapeDataString(o.AccountSid)}/Messages.json")
        {
            Content = new FormUrlEncodedContent(form)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{o.AccountSid}:{o.AuthToken}")));

        using var json = await Sms.SendAsync(http, request, "Twilio", cancellationToken, acceptErrorBody: true);
        string? sid = Sms.String(json.RootElement, "sid");
        if (sid is null)
            throw new MessagingException($"Twilio refused the message ({Sms.String(json.RootElement, "code") ?? "?"}: {Sms.String(json.RootElement, "message")}).");
        return new SmsResult(sid);
    }
}

internal static class Sms
{
    public static async Task<JsonDocument> SendAsync(HttpClient http, HttpRequestMessage request, string provider, CancellationToken cancellationToken, bool acceptErrorBody = false)
    {
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, cancellationToken); }
        catch (HttpRequestException ex) { throw new MessagingException($"{provider} could not be reached.", ex); }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested) { throw new MessagingException($"{provider} did not answer in time.", ex); }

        using (response)
        {
            if (!response.IsSuccessStatusCode && !acceptErrorBody)
                throw new MessagingException($"{provider} returned HTTP {(int)response.StatusCode}.");
            try { return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken); }
            catch (JsonException ex) { throw new MessagingException($"{provider} returned HTTP {(int)response.StatusCode} with an unreadable body.", ex); }
        }
    }

    public static string? String(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null
            : null;
}

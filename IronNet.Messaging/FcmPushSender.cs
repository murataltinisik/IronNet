using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IronNet.Core.Messaging;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Messaging;

/// <summary>Bound from "IronNet:Services:Push:Fcm".</summary>
public class FcmOptions : IValidatedOptions
{
    /// <summary>The service account JSON downloaded from the Firebase console (as text), or…</summary>
    public string? ServiceAccountJson { get; set; }
    /// <summary>…the path of that file. Keep it out of source control.</summary>
    public string? ServiceAccountFile { get; set; }
    /// <summary>Sends at most this many device requests at once.</summary>
    public int Concurrency { get; set; } = 8;

    public IEnumerable<string> Validate() => new OptionErrors()
        .When(string.IsNullOrWhiteSpace(ServiceAccountJson) && string.IsNullOrWhiteSpace(ServiceAccountFile), "ServiceAccountJson or ServiceAccountFile is required.")
        .When(!string.IsNullOrWhiteSpace(ServiceAccountFile) && !File.Exists(ServiceAccountFile), $"ServiceAccountFile: '{ServiceAccountFile}' does not exist.")
        .Between(Concurrency, 1, 100, "Concurrency");
}

/// <summary>
/// Firebase Cloud Messaging HTTP v1. The service account signs a JWT that is
/// exchanged for an OAuth token (cached until shortly before it expires);
/// each device gets its own request, and tokens FCM no longer knows are
/// reported as invalid.
/// </summary>
public sealed class FcmPushSender : IPushSender
{
    private const string Scope = "https://www.googleapis.com/auth/firebase.messaging";

    private readonly Func<HttpClient> _http;
    private readonly IOptions<FcmOptions> options;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private readonly TimeProvider _clock;

    /// <summary>The sender lives for the whole application (token cache); clients come from the factory so handlers rotate.</summary>
    public FcmPushSender(IHttpClientFactory clients, IOptions<FcmOptions> options, TimeProvider? clock = null)
        : this(() => clients.CreateClient(nameof(FcmPushSender)), options, clock) { }

    public FcmPushSender(HttpClient http, IOptions<FcmOptions> options, TimeProvider? clock = null)
        : this(() => http, options, clock) { }

    private FcmPushSender(Func<HttpClient> http, IOptions<FcmOptions> options, TimeProvider? clock)
    {
        _http = http;
        this.options = options;
        _clock = clock ?? TimeProvider.System;
    }
    private ServiceAccount? _account;
    private (string Token, DateTimeOffset Expires)? _accessToken;

    private sealed record ServiceAccount(string ProjectId, string ClientEmail, string PrivateKey, string TokenUri);

    public async Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken = default)
    {
        var tokens = message.Tokens.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().ToList();
        if (tokens.Count == 0) return new PushResult(0, []);

        string accessToken = await AccessTokenAsync(cancellationToken);
        var account = Account();
        string url = $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(account.ProjectId)}/messages:send";

        int sent = 0;
        var invalid = new List<string>();
        var errors = new List<string>();
        using var gate = new SemaphoreSlim(options.Value.Concurrency);

        await Task.WhenAll(tokens.Select(async token =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var outcome = await SendOneAsync(url, accessToken, token, message, cancellationToken);
                lock (invalid)
                {
                    if (outcome is null) sent++;
                    else if (outcome == "invalid") invalid.Add(token);
                    else errors.Add(outcome);
                }
            }
            finally { gate.Release(); }
        }));

        // Dead tokens are a result, not a failure; anything else with nothing sent is retried.
        if (sent == 0 && errors.Count > 0) throw new MessagingException($"FCM refused the notification: {errors[0]}");
        return new PushResult(sent, invalid);
    }

    /// <returns>null when accepted, "invalid" for a dead token, otherwise the error.</returns>
    private async Task<string?> SendOneAsync(string url, string accessToken, string token, PushMessage message, CancellationToken cancellationToken)
    {
        var body = new Dictionary<string, object?>
        {
            ["token"] = token,
            ["notification"] = new { title = message.Title, body = message.Body },
            ["data"] = message.Data.Count > 0 ? message.Data : null
        };
        if (!string.IsNullOrEmpty(message.Link)) body["webpush"] = new { fcm_options = new { link = message.Link } };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { message = body }, options: new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        try
        {
            using var response = await _http().SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode) return null;

            string text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound || text.Contains("UNREGISTERED") || text.Contains("registration token is not a valid"))
                return "invalid";
            return $"HTTP {(int)response.StatusCode}";
        }
        catch (HttpRequestException ex) { return ex.Message; }
    }

    private async Task<string> AccessTokenAsync(CancellationToken cancellationToken)
    {
        if (_accessToken is { } cached && cached.Expires > _clock.GetUtcNow().AddMinutes(5)) return cached.Token;

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (_accessToken is { } again && again.Expires > _clock.GetUtcNow().AddMinutes(5)) return again.Token;

            var account = Account();
            var now = _clock.GetUtcNow();
            string assertion = SignJwt(account, now);
            using var response = await _http().PostAsync(account.TokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion
            }), cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new MessagingException($"Google refused the service account (HTTP {(int)response.StatusCode}).");

            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            string token = json.RootElement.GetProperty("access_token").GetString()!;
            int expiresIn = json.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
            _accessToken = (token, now.AddSeconds(expiresIn));
            return token;
        }
        finally { _tokenLock.Release(); }
    }

    private static string SignJwt(ServiceAccount account, DateTimeOffset now)
    {
        static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        string header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        string payload = B64(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = account.ClientEmail,
            scope = Scope,
            aud = account.TokenUri,
            iat = now.ToUnixTimeSeconds(),
            exp = now.AddHours(1).ToUnixTimeSeconds()
        }));

        using var rsa = RSA.Create();
        rsa.ImportFromPem(account.PrivateKey);
        byte[] signature = rsa.SignData(Encoding.ASCII.GetBytes($"{header}.{payload}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{header}.{payload}.{B64(signature)}";
    }

    private ServiceAccount Account()
    {
        if (_account is not null) return _account;
        var o = options.Value;
        string json = !string.IsNullOrWhiteSpace(o.ServiceAccountJson) ? o.ServiceAccountJson : File.ReadAllText(o.ServiceAccountFile!);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string Get(string name) => root.TryGetProperty(name, out var v) && v.GetString() is { Length: > 0 } s
            ? s : throw new MessagingException($"The FCM service account has no '{name}'.");

        return _account = new ServiceAccount(Get("project_id"), Get("client_email"), Get("private_key"),
            root.TryGetProperty("token_uri", out var uri) ? uri.GetString()! : "https://oauth2.googleapis.com/token");
    }
}

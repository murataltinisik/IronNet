using System.Text.Json;
using System.Text.Json.Serialization;
using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using IronNet.Core.Recaptcha;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IronNet.Recaptcha;

/// <summary>Bound from "IronNet:Services:Turnstile".</summary>
public class TurnstileOptions : IValidatedOptions
{
    public string SecretKey { get; set; } = string.Empty;
    public string[] AllowedHostnames { get; set; } = [];

    public IEnumerable<string> Validate() => new OptionErrors().Required(SecretKey, "SecretKey");
}

/// <summary>Bound from "IronNet:Services:HCaptcha".</summary>
public class HCaptchaOptions : IValidatedOptions
{
    public string SecretKey { get; set; } = string.Empty;
    /// <summary>The site key the widget uses; tokens solved for another site key are refused.</summary>
    public string SiteKey { get; set; } = string.Empty;
    public string[] AllowedHostnames { get; set; } = [];

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(SecretKey, "SecretKey")
        .Required(SiteKey, "SiteKey");
}

/// <summary>The siteverify reply shared by Turnstile and hCaptcha.</summary>
public sealed class SiteVerifyResponse
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("hostname")] public string? Hostname { get; set; }
    [JsonPropertyName("action")] public string? Action { get; set; }
    /// <summary>hCaptcha Enterprise: risk, 0 = human, 1 = bot.</summary>
    [JsonPropertyName("score")] public double? Score { get; set; }
    [JsonPropertyName("error-codes")] public string[]? ErrorCodes { get; set; }
}

/// <summary>Shared siteverify call: a refused or unreachable verification is a failed check, never an exception.</summary>
public abstract class SiteVerifyCaptchaService(HttpClient http, ILogger logger, IIpService? ip) : IRecaptchaService
{
    private const int MaxTokenLength = 4096;

    protected abstract string Url { get; }
    protected abstract string Name { get; }
    protected abstract string[] AllowedHostnames { get; }
    protected abstract Dictionary<string, string> Parameters(string token);
    protected abstract RecaptchaResult Result(SiteVerifyResponse response, bool hostnameOk);

    public async Task<RecaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength) return new RecaptchaResult(false, 0);

        SiteVerifyResponse? response;
        try
        {
            var parameters = Parameters(token);
            // The client's address lets the provider tie the token to who solved it.
            if (ip?.GetIpAddress() is { Length: > 0 } address) parameters["remoteip"] = address;

            using var content = new FormUrlEncodedContent(parameters);
            using var reply = await http.PostAsync(Url, content, cancellationToken);
            if (!reply.IsSuccessStatusCode)
            {
                logger.LogWarning("{Captcha} verification returned HTTP {StatusCode}", Name, (int)reply.StatusCode);
                return new RecaptchaResult(false, 0);
            }
            response = await reply.Content.ReadFromJsonAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Captcha} verification could not reach the provider", Name);
            return new RecaptchaResult(false, 0);
        }

        if (response is null) return new RecaptchaResult(false, 0);
        if (!response.Success && response.ErrorCodes is { Length: > 0 } codes)
            logger.LogInformation("{Captcha} refused the token: {Errors}", Name, string.Join(",", codes));

        bool hostnameOk = AllowedHostnames.Length == 0
                          || response.Hostname is not null && AllowedHostnames.Contains(response.Hostname, StringComparer.OrdinalIgnoreCase);
        return Result(response, hostnameOk);
    }
}

internal static class SiteVerifyJson
{
    public static async Task<SiteVerifyResponse?> ReadFromJsonAsync(this HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        return await JsonSerializer.DeserializeAsync<SiteVerifyResponse>(stream, cancellationToken: cancellationToken);
    }
}

/// <summary>Cloudflare Turnstile. No score: a successful token counts as 1.0.</summary>
public sealed class TurnstileService(HttpClient http, IOptions<TurnstileOptions> options, ILogger<TurnstileService>? logger = null, IIpService? ip = null)
    : SiteVerifyCaptchaService(http, (ILogger?)logger ?? NullLogger.Instance, ip)
{
    protected override string Url => "https://challenges.cloudflare.com/turnstile/v0/siteverify";
    protected override string Name => "Turnstile";
    protected override string[] AllowedHostnames => options.Value.AllowedHostnames;

    protected override Dictionary<string, string> Parameters(string token) => new() { ["secret"] = options.Value.SecretKey, ["response"] = token };

    protected override RecaptchaResult Result(SiteVerifyResponse response, bool hostnameOk)
    {
        bool ok = response.Success && hostnameOk;
        return new RecaptchaResult(ok, ok ? 1.0 : 0, response.Action);
    }
}

/// <summary>hCaptcha. No actions; Enterprise risk scores are turned into "how human" (1 - risk).</summary>
public sealed class HCaptchaService(HttpClient http, IOptions<HCaptchaOptions> options, ILogger<HCaptchaService>? logger = null, IIpService? ip = null)
    : SiteVerifyCaptchaService(http, (ILogger?)logger ?? NullLogger.Instance, ip)
{
    protected override string Url => "https://api.hcaptcha.com/siteverify";
    protected override string Name => "hCaptcha";
    protected override string[] AllowedHostnames => options.Value.AllowedHostnames;

    protected override Dictionary<string, string> Parameters(string token) => new()
    {
        ["secret"] = options.Value.SecretKey,
        ["response"] = token,
        ["sitekey"] = options.Value.SiteKey
    };

    protected override RecaptchaResult Result(SiteVerifyResponse response, bool hostnameOk)
    {
        bool ok = response.Success && hostnameOk;
        double score = !ok ? 0 : response.Score is { } risk ? Math.Clamp(1 - risk, 0, 1) : 1.0;
        return new RecaptchaResult(ok, score, null, HasActions: false);
    }
}

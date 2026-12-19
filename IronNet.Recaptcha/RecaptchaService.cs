using System.Text.Json;
using IronNet.Core.Interfaces;
using IronNet.Core.Recaptcha;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IronNet.Recaptcha;

/// <summary>
/// Verifies reCAPTCHA v3 tokens with Google. Any failure to reach Google is
/// reported as an unsuccessful result (and logged), never as an exception:
/// a Google outage must not turn login/register into 500 errors and alert mails.
/// </summary>
public class RecaptchaService : IRecaptchaService
{
    private const string VerifyUrl = "https://www.google.com/recaptcha/api/siteverify";

    private readonly HttpClient _httpClient;
    private readonly RecaptchaOptions _options;
    private readonly ILogger<RecaptchaService> _logger;

    public RecaptchaService(HttpClient httpClient, IOptions<RecaptchaOptions> options)
        : this(httpClient, options, NullLogger<RecaptchaService>.Instance) { }

    // Typed HTTP clients are built by ActivatorUtilities, which needs to be told
    // which of the two constructors to use.
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public RecaptchaService(HttpClient httpClient, IOptions<RecaptchaOptions> options, ILogger<RecaptchaService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_options.SecretKey))
            throw new InvalidOperationException("Recaptcha secret key is not configured.");
    }

    public async Task<RecaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return new RecaptchaResult(IsSuccess: false, Score: 0.0);

        RecaptchaApiResponse? apiResponse;

        try
        {
            var parameters = new Dictionary<string, string>
            {
                ["secret"] = _options.SecretKey,
                ["response"] = token
            };

            using var content = new FormUrlEncodedContent(parameters);
            using var response = await _httpClient.PostAsync(VerifyUrl, content, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("reCAPTCHA verification returned HTTP {StatusCode}", (int)response.StatusCode);
                return new RecaptchaResult(IsSuccess: false, Score: 0.0);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            apiResponse = await JsonSerializer.DeserializeAsync<RecaptchaApiResponse>(stream, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "reCAPTCHA verification could not reach Google");
            return new RecaptchaResult(IsSuccess: false, Score: 0.0);
        }

        if (apiResponse is null)
        {
            return new RecaptchaResult(IsSuccess: false, Score: 0.0);
        }

        bool hostnameOk = _options.AllowedHostnames.Length == 0
                          || (apiResponse.Hostname is not null
                              && _options.AllowedHostnames.Contains(apiResponse.Hostname, StringComparer.OrdinalIgnoreCase));

        bool isSuccess = apiResponse.Success
                         && hostnameOk
                         && apiResponse.Score >= _options.MinimumScore;

        return new RecaptchaResult(isSuccess, apiResponse.Score, apiResponse.Action);
    }
}

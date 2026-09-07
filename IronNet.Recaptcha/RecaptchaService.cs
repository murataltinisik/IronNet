using System.Text.Json;
using IronNet.Core.Interfaces;
using IronNet.Core.Recaptcha;
using Microsoft.Extensions.Options;

namespace IronNet.Recaptcha;

/// <summary>
/// Provides reCAPTCHA v3 token verification by calling Google's
/// siteverify API and evaluating the returned confidence score
/// against a configurable minimum threshold.
/// </summary>
public class RecaptchaService : IRecaptchaService
{
    private const string VerifyUrl = "https://www.google.com/recaptcha/api/siteverify";

    private readonly HttpClient _httpClient;
    private readonly RecaptchaOptions _options;

    public RecaptchaService(HttpClient httpClient, IOptions<RecaptchaOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;

        if (string.IsNullOrWhiteSpace(_options.SecretKey))
            throw new InvalidOperationException("Recaptcha secret key is not configured.");
    }

    public async Task<RecaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, string>
        {
            ["secret"] = _options.SecretKey,
            ["response"] = token
        };

        using var content = new FormUrlEncodedContent(parameters);

        // Google's siteverify endpoint expects a POST with form-encoded body,
        // not JSON, per their documented API contract.
        using var response = await _httpClient.PostAsync(VerifyUrl, content, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var apiResponse = await JsonSerializer.DeserializeAsync<RecaptchaApiResponse>(stream, cancellationToken: cancellationToken);

        if (apiResponse is null)
        {
            return new RecaptchaResult(IsSuccess: false, Score: 0.0);
        }

        // A verification only counts as successful if Google validated the
        // token AND the returned score meets the configured minimum threshold.
        bool isSuccess = apiResponse.Success && apiResponse.Score >= _options.MinimumScore;

        return new RecaptchaResult(isSuccess, apiResponse.Score, apiResponse.Action);
    }
}
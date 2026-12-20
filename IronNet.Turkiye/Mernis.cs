using System.Globalization;
using System.Security;
using System.Text;
using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Turkiye;

public enum IdentityCheck
{
    /// <summary>NVİ confirmed the number belongs to this name and birth year.</summary>
    Verified,
    /// <summary>NVİ answered: the number, name and birth year do not belong together.</summary>
    NotMatched,
    /// <summary>The number fails the check digits; NVİ was not asked.</summary>
    InvalidNumber,
    /// <summary>NVİ could not be reached or answered with an error. Decide yourself whether to let the user through.</summary>
    Unavailable
}

/// <summary>A person to check against the population register (MERNİS).</summary>
/// <param name="Tckn">11-digit T.C. kimlik no.</param>
/// <param name="FirstName">Every first name as registered ("Ahmet Mehmet").</param>
/// <param name="LastName">Surname as registered (the current one, after marriage).</param>
/// <param name="BirthYear">Year of birth.</param>
public sealed record IdentityQuery(string Tckn, string FirstName, string LastName, int BirthYear);

/// <summary>
/// Checks a TCKN with name and birth year against NVİ's public KPS service (TCKimlikNoDogrula): the
/// answer is only yes or no, nothing about the person is returned. Use it where the law or a contract
/// requires a real person (e-Arşiv to people above the limit, KYC, membership), not on every form.
/// </summary>
public interface IIdentityVerifier
{
    Task<IdentityCheck> VerifyAsync(IdentityQuery query, CancellationToken cancellationToken = default);
}

public sealed class MernisOptions : IValidatedOptions
{
    public string Endpoint { get; set; } = "https://tckimlik.nvi.gov.tr/Service/KPSPublic.asmx";
    public int TimeoutSeconds { get; set; } = 10;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(Endpoint, nameof(Endpoint))
        .AtLeast(TimeoutSeconds, 1, nameof(TimeoutSeconds));
}

public sealed class MernisIdentityVerifier(IHttpClientFactory http, IOptions<MernisOptions> options, ILogger<MernisIdentityVerifier> logger)
    : IIdentityVerifier
{
    public const string HttpClientName = "IronNet.Mernis";
    private const string Ns = "http://tckimlik.nvi.gov.tr/WS";
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public async Task<IdentityCheck> VerifyAsync(IdentityQuery query, CancellationToken cancellationToken = default)
    {
        if (!TurkishIds.IsValidTckn(query.Tckn)) return IdentityCheck.InvalidNumber;

        var request = new HttpRequestMessage(HttpMethod.Post, options.Value.Endpoint)
        {
            Content = new StringContent(Envelope(query), Encoding.UTF8, "text/xml")
        };
        request.Headers.Add("SOAPAction", $"\"{Ns}/TCKimlikNoDogrula\"");

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
            using var response = await http.CreateClient(HttpClientName).SendAsync(request, timeout.Token);
            string body = await response.Content.ReadAsStringAsync(timeout.Token);
            var result = XDocument.Parse(body).Descendants(XName.Get("TCKimlikNoDogrulaResult", Ns)).FirstOrDefault()?.Value;
            if (bool.TryParse(result, out bool verified)) return verified ? IdentityCheck.Verified : IdentityCheck.NotMatched;

            // A SOAP fault (e.g. an invalid birth year) or an unexpected page.
            logger.LogWarning("NVİ identity check answered {Status} without a result", (int)response.StatusCode);
            return IdentityCheck.Unavailable;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Xml.XmlException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The number and name are personal data: never log them.
            logger.LogWarning(ex, "NVİ identity check failed");
            return IdentityCheck.Unavailable;
        }
    }

    /// <summary>NVİ compares upper-case Turkish text: "ışık" must be "IŞIK", not "ISIK".</summary>
    internal static string Normalize(string name)
        => string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToUpper(Tr);

    internal static string Envelope(IdentityQuery query) =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/">
          <soap:Body>
            <TCKimlikNoDogrula xmlns="{Ns}">
              <TCKimlikNo>{query.Tckn}</TCKimlikNo>
              <Ad>{SecurityElement.Escape(Normalize(query.FirstName))}</Ad>
              <Soyad>{SecurityElement.Escape(Normalize(query.LastName))}</Soyad>
              <DogumYili>{query.BirthYear.ToString(CultureInfo.InvariantCulture)}</DogumYili>
            </TCKimlikNoDogrula>
          </soap:Body>
        </soap:Envelope>
        """;
}

public static class MernisExtensions
{
    /// <summary>NVİ's public TCKN check as <see cref="IIdentityVerifier"/> (options "IronNet:Services:Mernis").</summary>
    public static IServiceCollection AddIronNetMernis(this IServiceCollection services, IConfiguration? configuration = null)
    {
        services.AddIronNetOptions<MernisOptions>(configuration, "IronNet:Services:Mernis");
        services.AddHttpClient(MernisIdentityVerifier.HttpClientName);
        services.TryAddSingleton<IIdentityVerifier, MernisIdentityVerifier>();
        return services;
    }
}

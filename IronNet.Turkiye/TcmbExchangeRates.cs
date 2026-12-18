using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Xml.Linq;
using IronNet.Core.Money;
using IronNet.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.Turkiye;

/// <summary>Which of the four TCMB rates a conversion uses.</summary>
public enum TcmbRateType
{
    /// <summary>Döviz alış: the rate the tax law (VUK) uses for foreign currency invoices.</summary>
    ForexBuying,
    ForexSelling,
    BanknoteBuying,
    BanknoteSelling
}

/// <summary>Bound from "IronNet:Services:Tcmb".</summary>
public class TcmbOptions : IValidatedOptions
{
    public string BaseUrl { get; set; } = "https://www.tcmb.gov.tr/kurlar/";
    public TcmbRateType RateType { get; set; } = TcmbRateType.ForexBuying;
    /// <summary>How long the latest bulletin (today.xml) is kept; past bulletins never change and stay cached.</summary>
    public int LatestCacheMinutes { get; set; } = 15;
    /// <summary>Days to step back over weekends and holidays before giving up.</summary>
    public int LookBackDays { get; set; } = 10;
    public int TimeoutSeconds { get; set; } = 10;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(BaseUrl, "BaseUrl")
        .When(!Uri.TryCreate(BaseUrl, UriKind.Absolute, out _), "BaseUrl: must be an absolute URL.")
        .Between(LatestCacheMinutes, 0, 1440, "LatestCacheMinutes")
        .Between(LookBackDays, 1, 30, "LookBackDays")
        .Between(TimeoutSeconds, 1, 120, "TimeoutSeconds");
}

/// <summary>
/// Indicative exchange rates of the Central Bank of the Republic of Türkiye
/// (TCMB), published on working days at 15:30 Istanbul time: TRY per unit of
/// each currency. A bulletin is valid for the next day's transactions, so a
/// foreign currency invoice dated D uses the bulletin of D - 1 (or the last
/// one before it): <c>GetRatesAsync(invoiceDate.AddDays(-1))</c>.
/// </summary>
public sealed class TcmbExchangeRateProvider(
    IHttpClientFactory httpClients,
    IOptions<TcmbOptions> options,
    ILogger<TcmbExchangeRateProvider> logger,
    TimeProvider? clock = null) : IExchangeRateProvider
{
    public const string HttpClientName = "IronNet.Tcmb";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    // Past bulletins never change; a day without one (weekend, holiday) is stored as null.
    private readonly ConcurrentDictionary<DateOnly, ExchangeRateTable?> _days = new();
    private (ExchangeRateTable Table, DateTimeOffset Until)? _latest;

    public async Task<ExchangeRateTable?> GetRatesAsync(DateOnly? date = null, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        DateOnly today = Today();
        if (date is null || date.Value >= today)
        {
            var latest = await LatestAsync(cancellationToken);
            if (latest is not null && (date is null || latest.Date <= date.Value)) return latest;
            date = today.AddDays(-1);
        }

        for (int back = 0; back <= o.LookBackDays; back++)
        {
            DateOnly day = date.Value.AddDays(-back);
            if (_days.TryGetValue(day, out var cached))
            {
                if (cached is not null) return cached;
                continue;
            }

            var (failed, table) = await FetchAsync($"{day:yyyyMM}/{day:ddMMyyyy}.xml", cancellationToken);
            if (failed) return null;   // the site did not answer: do not remember the day as empty
            if (_days.Count > 1000) _days.Clear();
            _days[day] = table;
            if (table is not null) return table;
        }
        return null;
    }

    private async Task<ExchangeRateTable?> LatestAsync(CancellationToken cancellationToken)
    {
        if (_latest is { } cached && cached.Until > _clock.GetUtcNow()) return cached.Table;
        var (_, table) = await FetchAsync("today.xml", cancellationToken);
        if (table is not null)
            _latest = (table, _clock.GetUtcNow().AddMinutes(options.Value.LatestCacheMinutes));
        return table;
    }

    /// <summary>A 404 is "no bulletin that day" (no table, not failed); other errors are logged and marked failed.</summary>
    private async Task<(bool Failed, ExchangeRateTable? Table)> FetchAsync(string path, CancellationToken cancellationToken)
    {
        var o = options.Value;
        try
        {
            var client = httpClients.CreateClient(HttpClientName);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(o.TimeoutSeconds));
            using var response = await client.GetAsync(new Uri(new Uri(o.BaseUrl), path), timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) return (false, null);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var document = await XDocument.LoadAsync(stream, LoadOptions.None, timeout.Token);
            return (false, Parse(document, o.RateType));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Xml.XmlException or FormatException
                                  && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(e, "TCMB exchange rates could not be read from {Path}", path);
            return (true, null);
        }
    }

    /// <summary>Reads a TCMB bulletin (kurlar/*.xml).</summary>
    internal static ExchangeRateTable Parse(XDocument document, TcmbRateType rateType)
    {
        var root = document.Root ?? throw new FormatException("Empty TCMB bulletin.");
        // Date="12/18/2024" (month first); Tarih="18.12.2024" as a fallback.
        DateOnly date = root.Attribute("Date")?.Value is { } us
                        && DateOnly.TryParseExact(us, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d1)
            ? d1
            : DateOnly.ParseExact(root.Attribute("Tarih")?.Value ?? throw new FormatException("TCMB bulletin without a date."),
                "dd.MM.yyyy", CultureInfo.InvariantCulture);

        var rates = new Dictionary<string, decimal>(StringComparer.Ordinal) { ["TRY"] = 1m };
        foreach (var currency in root.Elements("Currency"))
        {
            string? code = currency.Attribute("CurrencyCode")?.Value ?? currency.Attribute("Kod")?.Value;
            string? value = currency.Element(rateType.ToString())?.Value;
            if (code is not { Length: 3 } || string.IsNullOrWhiteSpace(value)) continue;
            if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) || rate <= 0) continue;

            // JPY and some others are quoted per 100 units.
            decimal unit = decimal.TryParse(currency.Element("Unit")?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var u) && u > 0 ? u : 1m;
            rates[code.ToUpperInvariant()] = rate / unit;
        }
        return new ExchangeRateTable("TRY", date, rates);
    }

    private DateOnly Today()
    {
        TimeZoneInfo istanbul;
        try
        {
            istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Türkiye has stayed on UTC+3 all year since 2016.
            istanbul = TimeZoneInfo.CreateCustomTimeZone("TRT", TimeSpan.FromHours(3), "TRT", "TRT");
        }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), istanbul).DateTime);
    }
}

public static class TcmbExtensions
{
    /// <summary>
    /// TCMB rates as the <see cref="IExchangeRateProvider"/>, and <see cref="IExchangeRates"/>
    /// for conversions: <c>await rates.ConvertAsync(Money.Try(1000), "USD")</c>.
    /// </summary>
    public static IServiceCollection AddIronNetTcmbExchangeRates(this IServiceCollection services, IConfiguration? configuration = null)
    {
        services.AddIronNetOptions<TcmbOptions>(configuration, "IronNet:Services:Tcmb");
        services.AddHttpClient(TcmbExchangeRateProvider.HttpClientName);
        services.TryAddSingleton<IExchangeRateProvider>(sp => new TcmbExchangeRateProvider(
            sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IOptions<TcmbOptions>>(),
            sp.GetRequiredService<ILogger<TcmbExchangeRateProvider>>(), sp.GetService<TimeProvider>()));
        services.TryAddSingleton<IExchangeRates, ExchangeRates>();
        return services;
    }
}

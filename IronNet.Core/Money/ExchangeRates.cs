using IronNet.Core.Exceptions;

namespace IronNet.Core.Money;

/// <summary>
/// Rates of one bulletin: how many <see cref="BaseCurrency"/> units one unit of
/// each currency costs (TCMB: TRY per 1 USD, per 1 JPY…). The base currency
/// itself is in the table with 1.
/// </summary>
public sealed record ExchangeRateTable(string BaseCurrency, DateOnly Date, IReadOnlyDictionary<string, decimal> Rates)
{
    /// <summary>Units of <paramref name="to"/> for one unit of <paramref name="from"/>, crossing through the base currency; null when either is missing.</summary>
    public decimal? Rate(string from, string to)
    {
        from = Currencies.Normalize(from);
        to = Currencies.Normalize(to);
        if (from == to) return 1m;
        return Rates.TryGetValue(from, out var f) && Rates.TryGetValue(to, out var t) && t != 0 ? f / t : null;
    }
}

/// <summary>A source of exchange rates (a central bank, a market data service).</summary>
public interface IExchangeRateProvider
{
    /// <summary>
    /// The bulletin of <paramref name="date"/>, or of the last day before it
    /// with one (weekends, holidays); null <paramref name="date"/> = the latest.
    /// Null when nothing could be found.
    /// </summary>
    Task<ExchangeRateTable?> GetRatesAsync(DateOnly? date = null, CancellationToken cancellationToken = default);
}

/// <summary>Converts amounts with the registered <see cref="IExchangeRateProvider"/>.</summary>
public interface IExchangeRates
{
    /// <summary>Units of <paramref name="to"/> for one <paramref name="from"/>. Throws <see cref="ExchangeRateUnavailableException"/> when unknown.</summary>
    Task<decimal> GetRateAsync(string from, string to, DateOnly? date = null, CancellationToken cancellationToken = default);

    /// <summary><paramref name="money"/> in <paramref name="currency"/>, rounded to its minor unit.</summary>
    Task<Money> ConvertAsync(Money money, string currency, DateOnly? date = null, CancellationToken cancellationToken = default);
}

public sealed class ExchangeRates(IExchangeRateProvider provider) : IExchangeRates
{
    public async Task<decimal> GetRateAsync(string from, string to, DateOnly? date = null, CancellationToken cancellationToken = default)
    {
        if (Currencies.Normalize(from) == Currencies.Normalize(to)) return 1m;
        var table = await provider.GetRatesAsync(date, cancellationToken)
                    ?? throw new ExchangeRateUnavailableException($"No exchange rates for {date?.ToString("yyyy-MM-dd") ?? "today"}.");
        return table.Rate(from, to)
               ?? throw new ExchangeRateUnavailableException($"No {from}/{to} rate in the bulletin of {table.Date:yyyy-MM-dd}.");
    }

    public async Task<Money> ConvertAsync(Money money, string currency, DateOnly? date = null, CancellationToken cancellationToken = default)
    {
        decimal rate = await GetRateAsync(money.Currency, currency, date, cancellationToken);
        return new Money(money.Amount * rate, currency).Round();
    }
}

/// <summary>A rate could not be found (unknown currency, source unreachable). Answered with 503.</summary>
public class ExchangeRateUnavailableException(string message) : SafeException(message)
{
    public override int StatusCode => 503;
}

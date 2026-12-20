<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Turkiye

## Registration

- `IServiceCollection AddIronNetTcmbExchangeRates(this IServiceCollection services, IConfiguration? configuration = null)`: TCMB rates as the `IExchangeRateProvider`, and `IExchangeRates` for conversions: `await rates.ConvertAsync(Money.Try(1000), "USD")`.

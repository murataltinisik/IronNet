<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Turkiye

## Registration

- `IServiceCollection AddIronNetMernis(this IServiceCollection services, IConfiguration? configuration = null)`: NVİ's public TCKN check as `IIdentityVerifier` (options "IronNet:Services:Mernis").
- `IServiceCollection AddIronNetTcmbExchangeRates(this IServiceCollection services, IConfiguration? configuration = null)`: TCMB rates as the `IExchangeRateProvider`, and `IExchangeRates` for conversions: `await rates.ConvertAsync(Money.Try(1000), "USD")`.

## `IIdentityVerifier`

Checks a TCKN with name and birth year against NVİ's public KPS service (TCKimlikNoDogrula): the answer is only yes or no, nothing about the person is returned. Use it where the law or a contract requires a real person (e-Arşiv to people above the limit, KYC, membership), not on every form.

- `Task<IdentityCheck> VerifyAsync(IdentityQuery query, CancellationToken cancellationToken = default)`

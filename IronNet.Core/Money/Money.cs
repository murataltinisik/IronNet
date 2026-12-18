using System.Globalization;
using System.Text.Json.Serialization;

namespace IronNet.Core.Money;

/// <summary>
/// An amount with its currency. Arithmetic refuses to mix currencies (a TRY
/// price plus a USD price is a bug, not a number), and splitting never loses
/// or invents a kuruş. Store it with EF Core as a complex property:
/// <c>builder.ComplexProperty(x => x.Price)</c>.
/// </summary>
public readonly struct Money : IEquatable<Money>, IComparable<Money>, IFormattable
{
    private readonly string _currency;

    /// <summary>The amount, as given (not rounded); see <see cref="Round"/>.</summary>
    public decimal Amount { get; init; }

    /// <summary>ISO 4217 code in upper case ("TRY").</summary>
    // init (not get-only) so EF Core maps the property and System.Text.Json can bind it.
    public string Currency
    {
        get => _currency;
        init => _currency = Currencies.Normalize(value);
    }

    [JsonConstructor]
    public Money(decimal amount, string currency)
    {
        Amount = amount;
        _currency = Currencies.Normalize(currency);
    }

    public static Money Zero(string currency) => new(0, currency);
    public static Money Try(decimal amount) => new(amount, "TRY");

    [JsonIgnore] public bool IsZero => Amount == 0;
    [JsonIgnore] public bool IsNegative => Amount < 0;

    /// <summary>Rounded to the currency's minor unit (2 digits for TRY, 0 for JPY, 3 for KWD), half away from zero.</summary>
    public Money Round(MidpointRounding mode = MidpointRounding.AwayFromZero)
        => new(Math.Round(Amount, Currencies.MinorDigits(Currency), mode), Currency);

    /// <summary><paramref name="percent"/> per cent of this amount, rounded (e.g. 20 % VAT).</summary>
    public Money Percent(decimal percent) => new Money(Amount * percent / 100m, Currency).Round();

    /// <summary>
    /// Splits the rounded amount in proportion to <paramref name="ratios"/>; the
    /// parts add up to it exactly, the leftover minor units going to the first
    /// parts. Allocate(1, 1, 1) of 100 TRY → 33.34, 33.33, 33.33.
    /// </summary>
    public Money[] Allocate(params decimal[] ratios)
    {
        if (ratios.Length == 0) throw new ArgumentException("At least one ratio is needed.", nameof(ratios));
        if (ratios.Any(r => r < 0)) throw new ArgumentException("Ratios cannot be negative.", nameof(ratios));
        decimal total = ratios.Sum();
        if (total == 0) throw new ArgumentException("Ratios cannot all be zero.", nameof(ratios));

        decimal unit = Currencies.MinorUnit(Currency);
        long units = (long)(Round().Amount / unit);
        long sign = Math.Sign(units);
        long absolute = Math.Abs(units);

        var shares = ratios.Select(r => (long)Math.Floor(absolute * r / total)).ToArray();
        long left = absolute - shares.Sum();
        for (int i = 0; left > 0; i = (i + 1) % shares.Length)
        {
            if (ratios[i] == 0) continue;
            shares[i]++;
            left--;
        }
        string currency = Currency;
        return shares.Select(s => new Money(sign * s * unit, currency)).ToArray();
    }

    /// <summary>Equal parts that add up exactly: Split(3) of 100 TRY → 33.34, 33.33, 33.33.</summary>
    public Money[] Split(int parts)
    {
        if (parts < 1) throw new ArgumentOutOfRangeException(nameof(parts));
        return Allocate(Enumerable.Repeat(1m, parts).ToArray());
    }

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount, Same(a, b));
    public static Money operator -(Money a, Money b) => new(a.Amount - b.Amount, Same(a, b));
    public static Money operator -(Money a) => new(-a.Amount, a.Currency);
    public static Money operator *(Money a, decimal factor) => new(a.Amount * factor, a.Currency);
    public static Money operator *(decimal factor, Money a) => a * factor;
    public static Money operator /(Money a, decimal divisor) => new(a.Amount / divisor, a.Currency);
    public static bool operator ==(Money a, Money b) => a.Equals(b);
    public static bool operator !=(Money a, Money b) => !a.Equals(b);
    public static bool operator <(Money a, Money b) => a.CompareTo(b) < 0;
    public static bool operator >(Money a, Money b) => a.CompareTo(b) > 0;
    public static bool operator <=(Money a, Money b) => a.CompareTo(b) <= 0;
    public static bool operator >=(Money a, Money b) => a.CompareTo(b) >= 0;

    /// <summary>The sum of <paramref name="items"/>; <paramref name="currency"/> is the result of an empty list.</summary>
    public static Money Sum(IEnumerable<Money> items, string currency)
    {
        var sum = Zero(currency);
        foreach (var item in items) sum += item;
        return sum;
    }

    public bool Equals(Money other) => Amount == other.Amount && Currency == other.Currency;
    public override bool Equals(object? obj) => obj is Money other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Amount, Currency);

    public int CompareTo(Money other)
    {
        Same(this, other);
        return Amount.CompareTo(other.Amount);
    }

    /// <summary>"1234.50 TRY" (invariant, no grouping, minor digits of the currency).</summary>
    public override string ToString() => ToString("F" + Currencies.MinorDigits(Currency), CultureInfo.InvariantCulture);

    /// <summary>The amount in <paramref name="provider"/>'s number format with the code: "1.234,50 TRY" for tr-TR.</summary>
    public string ToString(string? format, IFormatProvider? provider)
        => Amount.ToString(format ?? "N" + Currencies.MinorDigits(Currency), provider ?? CultureInfo.CurrentCulture) + " " + Currency;

    private static string Same(Money a, Money b)
    {
        // default(Money) has no currency; it only mixes with zero amounts of any currency.
        if (a.Currency is not null && a.Currency == b.Currency) return a.Currency;
        if (a.Currency is null && a.Amount == 0 && b.Currency is not null) return b.Currency;
        if (b.Currency is null && b.Amount == 0 && a.Currency is not null) return a.Currency;
        throw new CurrencyMismatchException(a.Currency, b.Currency);
    }
}

/// <summary>Two amounts in different currencies were combined without converting one of them.</summary>
public sealed class CurrencyMismatchException(string? left, string? right)
    : InvalidOperationException($"Cannot combine {left ?? "(none)"} and {right ?? "(none)"} amounts; convert one first.");

/// <summary>Facts about ISO 4217 currencies.</summary>
public static class Currencies
{
    private static readonly Dictionary<string, int> Digits = new(StringComparer.Ordinal)
    {
        ["JPY"] = 0, ["KRW"] = 0, ["ISK"] = 0, ["CLP"] = 0, ["VND"] = 0, ["HUF"] = 2,
        ["KWD"] = 3, ["BHD"] = 3, ["OMR"] = 3, ["JOD"] = 3, ["TND"] = 3, ["LYD"] = 3, ["IQD"] = 3
    };

    /// <summary>Digits after the decimal point (2 unless listed: JPY 0, KWD 3…).</summary>
    public static int MinorDigits(string? currency) => currency is not null && Digits.TryGetValue(currency, out var d) ? d : 2;

    /// <summary>The smallest amount: 0.01 for TRY.</summary>
    public static decimal MinorUnit(string? currency) => MinorDigits(currency) switch { 0 => 1m, 3 => 0.001m, _ => 0.01m };

    /// <summary>Upper case three-letter code; anything else is refused.</summary>
    public static string Normalize(string currency)
    {
        if (currency is null || currency.Length != 3 || !currency.All(char.IsAsciiLetter))
            throw new ArgumentException($"'{currency}' is not an ISO 4217 currency code.", nameof(currency));
        return currency.ToUpperInvariant();
    }
}

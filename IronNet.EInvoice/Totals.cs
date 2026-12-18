namespace IronNet.EInvoice;

/// <summary>One line's amounts, each rounded to the kuruş.</summary>
public sealed record LineTotals(
    decimal Gross,
    decimal Discount,
    decimal Net,
    decimal Vat,
    decimal Withheld);

/// <summary>VAT of one rate (and exemption code) over the whole invoice.</summary>
public sealed record VatSubtotal(decimal Rate, decimal Taxable, decimal Vat, string? ExemptionCode, string? ExemptionReason);

/// <summary>Withholding of one code over the whole invoice.</summary>
public sealed record WithholdingSubtotal(string Code, string? Name, decimal Percent, decimal VatBase, decimal Withheld);

/// <summary>
/// Invoice amounts as GİB checks them: line net = quantity × price − discount
/// (rounded); VAT per line, rounded, then summed, so the totals are exactly
/// the sum of the printed lines.
/// </summary>
public sealed record InvoiceTotals(
    IReadOnlyList<LineTotals> Lines,
    IReadOnlyList<VatSubtotal> Vat,
    IReadOnlyList<WithholdingSubtotal> Withholdings,
    decimal LineExtension,
    decimal Discounts,
    decimal TaxExclusive,
    decimal VatTotal,
    decimal TaxInclusive,
    decimal WithheldTotal,
    decimal Payable)
{
    public static InvoiceTotals Of(Invoice invoice)
    {
        var lines = invoice.Lines.Select(Line).ToList();
        var pairs = invoice.Lines.Zip(lines).ToList();

        var vat = pairs
            .GroupBy(p => (p.First.VatRate, Code: p.First.VatRate == 0 ? p.First.ExemptionCode : null))
            .Select(g => new VatSubtotal(g.Key.VatRate, g.Sum(p => p.Second.Net), g.Sum(p => p.Second.Vat), g.Key.Code,
                g.Select(p => p.First.ExemptionReason).FirstOrDefault(r => r is not null)))
            .OrderByDescending(v => v.Rate)
            .ToList();

        var withholdings = pairs
            .Where(p => p.First.Withholding is not null)
            .GroupBy(p => (p.First.Withholding!.Code, p.First.Withholding.Percent))
            .Select(g => new WithholdingSubtotal(g.Key.Code, g.First().First.Withholding!.Name, g.Key.Percent,
                g.Sum(p => p.Second.Vat), g.Sum(p => p.Second.Withheld)))
            .ToList();

        decimal net = lines.Sum(l => l.Net);
        decimal vatTotal = lines.Sum(l => l.Vat);
        decimal withheld = lines.Sum(l => l.Withheld);
        return new InvoiceTotals(lines, vat, withholdings,
            // "Mal hizmet toplam tutarı": before line discounts, which are shown as AllowanceTotalAmount.
            LineExtension: lines.Sum(l => l.Gross),
            Discounts: lines.Sum(l => l.Discount),
            TaxExclusive: net,
            VatTotal: vatTotal,
            TaxInclusive: net + vatTotal,
            WithheldTotal: withheld,
            Payable: net + vatTotal - withheld);
    }

    private static LineTotals Line(InvoiceLine line)
    {
        decimal gross = Round(line.Quantity * line.UnitPrice);
        decimal discount = line.DiscountPercent != 0 ? Round(gross * line.DiscountPercent / 100m) : Round(line.DiscountAmount);
        decimal net = gross - discount;
        decimal vat = Round(net * line.VatRate / 100m);
        decimal withheld = line.Withholding is { } w ? Round(vat * w.Percent / 100m) : 0m;
        return new LineTotals(gross, discount, net, vat, withheld);
    }

    internal static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>GİB invoice numbers: 3-character series + 4-digit year + 9-digit sequence.</summary>
public static class InvoiceNumbers
{
    /// <summary>("ABC", 2026, 1) → "ABC2026000000001".</summary>
    public static string Format(string series, int year, long sequence)
    {
        if (series.Length != 3 || !series.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("The series must be 3 letters or digits.", nameof(series));
        if (year is < 2000 or > 9999) throw new ArgumentOutOfRangeException(nameof(year));
        if (sequence is < 1 or > 999_999_999) throw new ArgumentOutOfRangeException(nameof(sequence));
        return $"{series.ToUpperInvariant()}{year:0000}{sequence:000000000}";
    }

    /// <summary>A well-formed number, otherwise false.</summary>
    public static bool TryParse(string? number, out string series, out int year, out long sequence)
    {
        series = "";
        year = 0;
        sequence = 0;
        if (number is not { Length: 16 } || !number[..3].All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c))) return false;
        if (!int.TryParse(number.AsSpan(3, 4), System.Globalization.NumberStyles.None, null, out year)) return false;
        if (!long.TryParse(number.AsSpan(7), System.Globalization.NumberStyles.None, null, out sequence) || sequence == 0) return false;
        series = number[..3];
        return true;
    }
}

/// <summary>
/// Hands out invoice numbers. GİB requires numbers of a series to follow each
/// other without gaps within a year, so take the next number in the same
/// transaction that saves the invoice (e.g. a row per series and year updated
/// with a concurrency token) and never reuse one.
/// </summary>
public interface IInvoiceNumberSequence
{
    Task<string> NextAsync(string series, int year, CancellationToken cancellationToken = default);
}

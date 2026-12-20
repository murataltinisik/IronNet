namespace IronNet.EInvoice;

/// <summary>Problems GİB or the integrator would refuse, found before sending.</summary>
public static class InvoiceChecks
{
    private static readonly decimal[] VatRates = [0m, 1m, 10m, 20m];

    /// <summary>Each problem as "Field: what is wrong"; empty when the invoice can be sent.</summary>
    public static IReadOnlyList<string> Validate(Invoice invoice)
    {
        var errors = new List<string>();
        if (!InvoiceNumbers.TryParse(invoice.Number, out _, out int year, out _))
            errors.Add("Number: must be 3 characters, a 4-digit year and a 9-digit sequence (ABC2026000000001).");
        else if (year != invoice.IssueDate.Year)
            errors.Add("Number: the year must be the issue date's year.");

        Party(errors, "Seller", invoice.Seller);
        Party(errors, "Buyer", invoice.Buyer);
        if (invoice.Seller.TaxOffice is null) errors.Add("Seller.TaxOffice: is required.");

        if (invoice.Currency is not { Length: 3 }) errors.Add("Currency: must be an ISO code.");
        else if (invoice.Currency != "TRY" && invoice.ExchangeRate is not > 0)
            errors.Add("ExchangeRate: is required for invoices not in TRY.");

        if (invoice.Lines.Count == 0) errors.Add("Lines: at least one line is required.");
        for (int i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            string at = $"Lines[{i}]";
            if (string.IsNullOrWhiteSpace(line.Name)) errors.Add($"{at}.Name: is required.");
            if (line.Quantity <= 0) errors.Add($"{at}.Quantity: must be positive.");
            if (line.UnitPrice < 0) errors.Add($"{at}.UnitPrice: cannot be negative.");
            if (line.DiscountPercent is < 0 or > 100) errors.Add($"{at}.DiscountPercent: must be between 0 and 100.");
            if (line.DiscountAmount < 0 || line.DiscountAmount > line.Quantity * line.UnitPrice) errors.Add($"{at}.DiscountAmount: must be between 0 and the line amount.");
            if (!VatRates.Contains(line.VatRate)) errors.Add($"{at}.VatRate: must be 0, 1, 10 or 20.");
            if (line.VatRate == 0 && string.IsNullOrWhiteSpace(line.ExemptionCode))
                errors.Add($"{at}.ExemptionCode: a line without VAT needs the GİB exemption code.");
            if (line.Withholding is { } w)
            {
                if (line.VatRate == 0) errors.Add($"{at}.Withholding: there is no VAT to withhold.");
                if (w.Percent is <= 0 or > 100) errors.Add($"{at}.Withholding.Percent: must be between 0 and 100.");
                if (invoice.Type != InvoiceType.Withholding) errors.Add($"{at}.Withholding: the invoice type must be Withholding (TEVKIFAT).");
            }
        }

        if (invoice.Type == InvoiceType.Withholding && invoice.Lines.All(l => l.Withholding is null))
            errors.Add("Type: a TEVKIFAT invoice needs at least one line with Withholding.");
        if (invoice.Type == InvoiceType.Return && invoice.ReturnOf is null)
            errors.Add("ReturnOf: a return (IADE) must name the invoice it returns.");
        if (invoice.Type == InvoiceType.Exemption && invoice.Lines.All(l => l.VatRate != 0))
            errors.Add("Type: an ISTISNA invoice needs at least one exempt line.");
        if (invoice.Profile == InvoiceProfile.Commercial && invoice.Type == InvoiceType.Return)
            errors.Add("Profile: returns cannot be sent as TICARIFATURA; use TEMELFATURA.");
        if (invoice.Profile != InvoiceProfile.Archive && invoice.Buyer.IsPerson && invoice.Buyer.TaxNumber == "11111111111")
            errors.Add("Buyer.TaxNumber: 11111111111 (unknown buyer) is only for e-Arşiv invoices.");
        return errors;
    }

    internal static void Party(List<string> errors, string at, InvoiceParty party)
    {
        if (party.TaxNumber is not ({ Length: 10 } or { Length: 11 }) || !party.TaxNumber.All(char.IsAsciiDigit))
            errors.Add($"{at}.TaxNumber: must be a 10-digit VKN or an 11-digit TCKN.");
        if (party.IsPerson && (string.IsNullOrWhiteSpace(party.FirstName) || string.IsNullOrWhiteSpace(party.LastName)))
            errors.Add($"{at}: a person (TCKN) needs FirstName and LastName.");
        if (!party.IsPerson && string.IsNullOrWhiteSpace(party.Name))
            errors.Add($"{at}.Name: a company (VKN) needs its title.");
        if (string.IsNullOrWhiteSpace(party.District)) errors.Add($"{at}.District: is required.");
        if (string.IsNullOrWhiteSpace(party.City)) errors.Add($"{at}.City: is required.");
    }
}

/// <summary>The invoice cannot be sent as it is; <see cref="Errors"/> lists why. Answered with 400.</summary>
public class InvalidInvoiceException(IReadOnlyList<string> errors)
    : IronNet.Core.Exceptions.SafeException("The invoice is not valid: " + string.Join(" ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

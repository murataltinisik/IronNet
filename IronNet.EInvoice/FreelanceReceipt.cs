using System.Collections.Concurrent;
using System.Globalization;
using System.Xml.Linq;
using static IronNet.EInvoice.UblWriter;

namespace IronNet.EInvoice;

public sealed class FreelanceReceiptLine
{
    /// <summary>"Danışmanlık hizmeti", "Avukatlık ücreti"…</summary>
    public required string Name { get; init; }
    /// <summary>The gross fee (brüt ücret) before income tax withholding and VAT.</summary>
    public required decimal Gross { get; init; }
    public decimal VatRate { get; init; } = 20;
}

/// <summary>
/// An e-SMM (serbest meslek makbuzu): a self-employed person's receipt, sent as a UBL-TR Invoice with ProfileID
/// EARSIVBELGE and type SERBESTMESLEKMAKBUZU through the integrator, like e-Arşiv.
/// </summary>
public sealed class FreelanceReceipt
{
    public required string Number { get; init; }
    public Guid Uuid { get; init; } = Guid.NewGuid();
    public required DateOnly IssueDate { get; init; }
    public TimeOnly IssueTime { get; init; } = new(12, 0);
    /// <summary>The self-employed issuer (usually a person with TCKN and tax office).</summary>
    public required InvoiceParty Issuer { get; init; }
    public required InvoiceParty Client { get; init; }
    public required IReadOnlyList<FreelanceReceiptLine> Lines { get; init; }
    /// <summary>
    /// Income tax withholding (gelir vergisi stopajı) in percent: 20 when the client is a company or another
    /// withholding agent, 0 for a private person. Null picks it from the client: 20 for a VKN, 0 for a TCKN.
    /// </summary>
    public decimal? IncomeTaxWithholdingPercent { get; init; }
    /// <summary>VAT withholding (KDV tevkifatı) in percent of the VAT, e.g. 50 for 5/10; 0 for none.</summary>
    public decimal VatWithholdingPercent { get; init; }
    public bool SentElectronically { get; init; } = true;
    public IReadOnlyList<string> Notes { get; init; } = [];

    public decimal IncomeTaxRate => IncomeTaxWithholdingPercent ?? (Client.IsPerson ? 0 : 20);
}

/// <summary>Amounts of an e-SMM, each rounded to the kuruş per line and summed.</summary>
public sealed record FreelanceReceiptTotals(decimal Gross, decimal IncomeTaxWithheld, decimal Vat, decimal VatWithheld,
    IReadOnlyList<(decimal Rate, decimal Taxable, decimal Vat)> VatByRate)
{
    /// <summary>What the client pays the issuer: gross − stopaj + VAT − withheld VAT.</summary>
    public decimal NetPaid => Gross - IncomeTaxWithheld + Vat - VatWithheld;

    public static FreelanceReceiptTotals Of(FreelanceReceipt receipt)
    {
        static decimal R(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        var lines = receipt.Lines.Select(l => (l.VatRate, Gross: R(l.Gross), Vat: R(l.Gross * l.VatRate / 100))).ToList();
        decimal gross = lines.Sum(l => l.Gross);
        decimal vat = lines.Sum(l => l.Vat);
        return new FreelanceReceiptTotals(gross, R(gross * receipt.IncomeTaxRate / 100), vat, R(vat * receipt.VatWithholdingPercent / 100),
            lines.GroupBy(l => l.VatRate).OrderByDescending(g => g.Key).Select(g => (g.Key, g.Sum(l => l.Gross), g.Sum(l => l.Vat))).ToList());
    }
}

public static class FreelanceReceiptWriter
{
    private static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";

    public static XDocument ToXml(FreelanceReceipt receipt, FreelanceReceiptTotals? totals = null)
    {
        totals ??= FreelanceReceiptTotals.Of(receipt);
        const string currency = "TRY";
        string id = receipt.Uuid.ToString().ToUpperInvariant();
        var root = new XElement(Inv + "Invoice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
            new XAttribute(Xsi + "schemaLocation", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2 UBL-Invoice-2.1.xsd"),
            Extensions(),
            Cb("UBLVersionID", "2.1"),
            Cb("CustomizationID", "TR1.2"),
            Cb("ProfileID", "EARSIVBELGE"),
            Cb("ID", receipt.Number),
            Cb("CopyIndicator", "false"),
            Cb("UUID", id),
            Cb("IssueDate", Date(receipt.IssueDate)),
            Cb("IssueTime", receipt.IssueTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            Cb("InvoiceTypeCode", "SERBESTMESLEKMAKBUZU"),
            receipt.Notes.Select(n => Cb("Note", n)),
            Cb("DocumentCurrencyCode", currency),
            Cb("LineCountNumeric", receipt.Lines.Count.ToString(CultureInfo.InvariantCulture)),
            // Integrators read how the receipt is delivered and that the amounts are gross from these references.
            Ca("AdditionalDocumentReference", Cb("ID", id), Cb("IssueDate", Date(receipt.IssueDate)),
                Cb("DocumentTypeCode", receipt.SentElectronically ? "ELEKTRONIK" : "KAGIT"), Cb("DocumentType", "SendingType")),
            Ca("AdditionalDocumentReference", Cb("ID", id), Cb("IssueDate", Date(receipt.IssueDate)),
                Cb("DocumentTypeCode", "BRUT"), Cb("DocumentType", "CalculationType")),
            Signature(receipt.Issuer, receipt.Number),
            Ca("AccountingSupplierParty", Party(receipt.Issuer)),
            Ca("AccountingCustomerParty", Party(receipt.Client)),
            Ca("TaxTotal",
                Amount("TaxAmount", totals.Vat + totals.IncomeTaxWithheld, currency),
                totals.IncomeTaxWithheld > 0 ? IncomeTax(totals.Gross, totals.IncomeTaxWithheld, receipt.IncomeTaxRate, currency) : null,
                totals.VatByRate.Select(v => Ca("TaxSubtotal",
                    Amount("TaxableAmount", v.Taxable, currency), Amount("TaxAmount", v.Vat, currency), Cb("Percent", Number(v.Rate)),
                    VatCategory(v.Rate, null, null)))),
            totals.VatWithheld > 0
                ? Ca("WithholdingTaxTotal", Amount("TaxAmount", totals.VatWithheld, currency),
                    Ca("TaxSubtotal", Amount("TaxableAmount", totals.Vat, currency), Amount("TaxAmount", totals.VatWithheld, currency),
                        Cb("Percent", Number(receipt.VatWithholdingPercent)), WithholdingCategory("9015", "KDV TEVKİFAT")))
                : null,
            Ca("LegalMonetaryTotal",
                Amount("LineExtensionAmount", totals.Gross, currency),
                Amount("TaxExclusiveAmount", totals.Gross, currency),
                Amount("TaxInclusiveAmount", totals.Gross + totals.Vat, currency),
                Amount("PayableAmount", totals.NetPaid, currency)),
            receipt.Lines.Select((line, i) =>
            {
                decimal gross = Math.Round(line.Gross, 2, MidpointRounding.AwayFromZero);
                decimal vat = Math.Round(gross * line.VatRate / 100, 2, MidpointRounding.AwayFromZero);
                decimal stopaj = Math.Round(gross * receipt.IncomeTaxRate / 100, 2, MidpointRounding.AwayFromZero);
                return Ca("InvoiceLine",
                    Cb("ID", (i + 1).ToString(CultureInfo.InvariantCulture)),
                    new XElement(Cbc + "InvoicedQuantity", new XAttribute("unitCode", "C62"), "1"),
                    Amount("LineExtensionAmount", gross, currency),
                    Ca("TaxTotal", Amount("TaxAmount", vat + stopaj, currency),
                        stopaj > 0 ? IncomeTax(gross, stopaj, receipt.IncomeTaxRate, currency) : null,
                        Ca("TaxSubtotal", Amount("TaxableAmount", gross, currency), Amount("TaxAmount", vat, currency),
                            Cb("Percent", Number(line.VatRate)), VatCategory(line.VatRate, null, null))),
                    Ca("Item", Cb("Name", line.Name)),
                    Ca("Price", Amount("PriceAmount", gross, currency)));
            }));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    public static byte[] ToBytes(FreelanceReceipt receipt) => Bytes(ToXml(receipt));

    private static XElement IncomeTax(decimal taxable, decimal amount, decimal rate, string currency) => Ca("TaxSubtotal",
        Amount("TaxableAmount", taxable, currency), Amount("TaxAmount", amount, currency), Cb("Percent", Number(rate)),
        Ca("TaxCategory", Ca("TaxScheme", Cb("Name", "GV STOPAJI"), Cb("TaxTypeCode", "0003"))));
}

public static class FreelanceReceiptChecks
{
    private static readonly decimal[] VatRates = [0m, 1m, 10m, 20m];

    public static IReadOnlyList<string> Validate(FreelanceReceipt receipt)
    {
        var errors = new List<string>();
        if (!InvoiceNumbers.TryParse(receipt.Number, out _, out int year, out _))
            errors.Add("Number: must be 3 characters, a 4-digit year and a 9-digit sequence (SMM2026000000001).");
        else if (year != receipt.IssueDate.Year)
            errors.Add("Number: the year must be the issue date's year.");
        InvoiceChecks.Party(errors, "Issuer", receipt.Issuer);
        InvoiceChecks.Party(errors, "Client", receipt.Client);
        if (receipt.Issuer.TaxOffice is null) errors.Add("Issuer.TaxOffice: is required.");
        if (receipt.IncomeTaxRate is < 0 or > 100) errors.Add("IncomeTaxWithholdingPercent: must be between 0 and 100.");
        if (receipt.VatWithholdingPercent is < 0 or > 100) errors.Add("VatWithholdingPercent: must be between 0 and 100.");
        if (receipt.Lines.Count == 0) errors.Add("Lines: at least one line is required.");
        for (int i = 0; i < receipt.Lines.Count; i++)
        {
            var line = receipt.Lines[i];
            if (string.IsNullOrWhiteSpace(line.Name)) errors.Add($"Lines[{i}].Name: is required.");
            if (line.Gross <= 0) errors.Add($"Lines[{i}].Gross: must be positive.");
            if (!VatRates.Contains(line.VatRate)) errors.Add($"Lines[{i}].VatRate: must be 0, 1, 10 or 20.");
        }
        return errors;
    }
}

/// <summary>The integrator side of e-SMM. Implement it for yours.</summary>
public interface IESmmProvider
{
    Task<EInvoiceSubmission> SendAsync(FreelanceReceipt receipt, byte[] xml, CancellationToken cancellationToken = default);
    Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default);
}

public interface IESmmService
{
    /// <summary>Checks the receipt and writes its XML; throws <see cref="InvalidInvoiceException"/>.</summary>
    byte[] Prepare(FreelanceReceipt receipt);
    Task<EInvoiceSubmission> SendAsync(FreelanceReceipt receipt, CancellationToken cancellationToken = default);
}

public sealed class ESmmService(IESmmProvider provider) : IESmmService
{
    public byte[] Prepare(FreelanceReceipt receipt)
    {
        var errors = FreelanceReceiptChecks.Validate(receipt);
        if (errors.Count > 0) throw new InvalidInvoiceException(errors);
        return FreelanceReceiptWriter.ToBytes(receipt);
    }

    public Task<EInvoiceSubmission> SendAsync(FreelanceReceipt receipt, CancellationToken cancellationToken = default)
        => provider.SendAsync(receipt, Prepare(receipt), cancellationToken);
}

public sealed class InMemoryESmmProvider : IESmmProvider
{
    private readonly ConcurrentDictionary<Guid, (FreelanceReceipt Receipt, byte[] Xml, EInvoiceSubmission State)> _sent = new();

    public IReadOnlyList<(FreelanceReceipt Receipt, byte[] Xml)> Sent => _sent.Values.Select(v => (v.Receipt, v.Xml)).ToList();

    public Task<EInvoiceSubmission> SendAsync(FreelanceReceipt receipt, byte[] xml, CancellationToken cancellationToken = default)
    {
        if (_sent.ContainsKey(receipt.Uuid) || _sent.Values.Any(v => v.Receipt.Number == receipt.Number))
            return Task.FromResult(new EInvoiceSubmission(receipt.Uuid, receipt.Number, EInvoiceStatus.Failed, "Duplicate receipt number or UUID."));
        var state = new EInvoiceSubmission(receipt.Uuid, receipt.Number, EInvoiceStatus.Sent);
        _sent[receipt.Uuid] = (receipt, xml, state);
        return Task.FromResult(state);
    }

    public Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)
        => Task.FromResult(_sent.TryGetValue(uuid, out var entry) ? entry.State : null);
}

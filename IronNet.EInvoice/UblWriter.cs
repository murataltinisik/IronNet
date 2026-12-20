using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IronNet.EInvoice;

/// <summary>
/// Writes an <see cref="Invoice"/> as a UBL-TR 1.2 document (UBL 2.1 Invoice).
/// The element order follows the UBL schema, which GİB validates strictly. The
/// XAdES signature is added by the integrator; the document carries the
/// cac:Signature reference and an empty extension slot for it.
/// </summary>
public static class UblWriter
{
    private static readonly XNamespace Inv = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    internal static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    internal static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    internal static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
    internal static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    public static XDocument ToXml(Invoice invoice, InvoiceTotals? totals = null)
    {
        totals ??= InvoiceTotals.Of(invoice);
        string currency = invoice.Currency;

        var root = new XElement(Inv + "Invoice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
            new XAttribute(Xsi + "schemaLocation", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2 UBL-Invoice-2.1.xsd"),
            Extensions(),
            Cb("UBLVersionID", "2.1"),
            Cb("CustomizationID", "TR1.2"),
            Cb("ProfileID", Profile(invoice.Profile)),
            Cb("ID", invoice.Number),
            Cb("CopyIndicator", "false"),
            Cb("UUID", invoice.Uuid.ToString().ToUpperInvariant()),
            Cb("IssueDate", invoice.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            Cb("IssueTime", invoice.IssueTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            Cb("InvoiceTypeCode", Type(invoice.Type)),
            invoice.Notes.Select(n => Cb("Note", n)),
            invoice.PaymentNote is { } payment ? Cb("Note", payment) : null,
            Cb("DocumentCurrencyCode", currency),
            Cb("LineCountNumeric", invoice.Lines.Count.ToString(CultureInfo.InvariantCulture)),
            invoice.OrderNumber is { } order
                ? Ca("OrderReference", Cb("ID", order), Cb("IssueDate", Date(invoice.OrderDate ?? invoice.IssueDate)))
                : null,
            invoice.ReturnOf is { } returned
                ? Ca("BillingReference", Ca("InvoiceDocumentReference", Cb("ID", returned.Number), Cb("IssueDate", Date(returned.Date))))
                : null,
            invoice.Profile == InvoiceProfile.Archive
                ? Ca("AdditionalDocumentReference",
                    Cb("ID", invoice.SentElectronically ? "ELEKTRONIK" : "KAGIT"),
                    Cb("IssueDate", Date(invoice.IssueDate)),
                    Cb("DocumentTypeCode", "SEND_TYPE"))
                : null,
            Signature(invoice.Seller, invoice.Number),
            Ca("AccountingSupplierParty", Party(invoice.Seller)),
            Ca("AccountingCustomerParty", Party(invoice.Buyer)),
            currency != "TRY" && invoice.ExchangeRate is { } rate
                ? Ca("PricingExchangeRate",
                    Cb("SourceCurrencyCode", currency),
                    Cb("TargetCurrencyCode", "TRY"),
                    Cb("CalculationRate", rate.ToString("0.######", CultureInfo.InvariantCulture)),
                    Cb("Date", Date(invoice.IssueDate)))
                : null,
            Ca("TaxTotal",
                Amount("TaxAmount", totals.VatTotal, currency),
                totals.Vat.Select(v => Ca("TaxSubtotal",
                    Amount("TaxableAmount", v.Taxable, currency),
                    Amount("TaxAmount", v.Vat, currency),
                    Cb("Percent", Number(v.Rate)),
                    VatCategory(v.Rate, v.ExemptionCode, v.ExemptionReason)))),
            totals.Withholdings.Count > 0
                ? Ca("WithholdingTaxTotal",
                    Amount("TaxAmount", totals.WithheldTotal, currency),
                    totals.Withholdings.Select(w => Ca("TaxSubtotal",
                        Amount("TaxableAmount", w.VatBase, currency),
                        Amount("TaxAmount", w.Withheld, currency),
                        Cb("Percent", Number(w.Percent)),
                        WithholdingCategory(w.Code, w.Name))))
                : null,
            Ca("LegalMonetaryTotal",
                Amount("LineExtensionAmount", totals.LineExtension, currency),
                Amount("TaxExclusiveAmount", totals.TaxExclusive, currency),
                Amount("TaxInclusiveAmount", totals.TaxInclusive, currency),
                Amount("AllowanceTotalAmount", totals.Discounts, currency),
                Amount("PayableAmount", totals.Payable, currency)),
            invoice.Lines.Select((line, i) => Line(line, totals.Lines[i], i + 1, currency)));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    /// <summary>The document as UTF-8 bytes with the XML declaration, ready for the integrator.</summary>
    public static byte[] ToBytes(Invoice invoice, InvoiceTotals? totals = null)
    {
        return Bytes(ToXml(invoice, totals));
    }

    /// <summary>The cac:Signature reference the integrator's XAdES signature points to.</summary>
    internal static XElement Signature(InvoiceParty signer, string number) => Ca("Signature",
        new XElement(Cbc + "ID", new XAttribute("schemeID", "VKN_TCKN"), signer.TaxNumber),
        Ca("SignatoryParty",
            Ca("PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", signer.Scheme), signer.TaxNumber)),
            Address(signer)),
        Ca("DigitalSignatureAttachment", Ca("ExternalReference", Cb("URI", "#Signature_" + number))));

    internal static XElement Extensions() => new(Ext + "UBLExtensions", new XElement(Ext + "UBLExtension", new XElement(Ext + "ExtensionContent")));

    /// <summary>UTF-8 without BOM, with the declaration: what integrators expect.</summary>
    internal static byte[] Bytes(XDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            document.Save(writer);
        return stream.ToArray();
    }

    private static XElement Line(InvoiceLine line, LineTotals t, int number, string currency) => Ca("InvoiceLine",
        Cb("ID", number.ToString(CultureInfo.InvariantCulture)),
        line.Note is { } note ? Cb("Note", note) : null,
        new XElement(Cbc + "InvoicedQuantity", new XAttribute("unitCode", line.UnitCode), Number(line.Quantity)),
        Amount("LineExtensionAmount", t.Net, currency),
        t.Discount > 0
            ? Ca("AllowanceCharge",
                Cb("ChargeIndicator", "false"),
                line.DiscountPercent != 0 ? Cb("MultiplierFactorNumeric", Number(line.DiscountPercent / 100m)) : null,
                Amount("Amount", t.Discount, currency),
                Amount("BaseAmount", t.Gross, currency))
            : null,
        Ca("TaxTotal",
            Amount("TaxAmount", t.Vat, currency),
            Ca("TaxSubtotal",
                Amount("TaxableAmount", t.Net, currency),
                Amount("TaxAmount", t.Vat, currency),
                Cb("Percent", Number(line.VatRate)),
                VatCategory(line.VatRate, line.VatRate == 0 ? line.ExemptionCode : null, line.ExemptionReason))),
        line.Withholding is { } w
            ? Ca("WithholdingTaxTotal",
                Amount("TaxAmount", t.Withheld, currency),
                Ca("TaxSubtotal",
                    Amount("TaxableAmount", t.Vat, currency),
                    Amount("TaxAmount", t.Withheld, currency),
                    Cb("Percent", Number(w.Percent)),
                    WithholdingCategory(w.Code, w.Name)))
            : null,
        Ca("Item",
            line.Description is { } description ? Cb("Description", description) : null,
            Cb("Name", line.Name),
            line.SellerItemCode is { } code ? Ca("SellersItemIdentification", Cb("ID", code)) : null),
        Ca("Price", Amount("PriceAmount", line.UnitPrice, currency, digits: 8)));

    internal static XElement Party(InvoiceParty party) => Ca("Party",
        party.Website is { } site ? Cb("WebsiteURI", site) : null,
        Ca("PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", party.Scheme), party.TaxNumber)),
        party.MersisNumber is { } mersis ? Ca("PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", "MERSISNO"), mersis)) : null,
        party.TradeRegistryNumber is { } registry ? Ca("PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", "TICARETSICILNO"), registry)) : null,
        party.IsPerson ? null : Ca("PartyName", Cb("Name", party.DisplayName)),
        Address(party),
        party.TaxOffice is { } office ? Ca("PartyTaxScheme", Ca("TaxScheme", Cb("Name", office))) : null,
        party.Phone is not null || party.Email is not null
            ? Ca("Contact",
                party.Phone is { } phone ? Cb("Telephone", phone) : null,
                party.Email is { } email ? Cb("ElectronicMail", email) : null)
            : null,
        party.IsPerson ? Ca("Person", Cb("FirstName", party.FirstName ?? ""), Cb("FamilyName", party.LastName ?? "")) : null);

    internal static XElement Address(InvoiceParty party) => Ca("PostalAddress",
        party.Street is { } street ? Cb("StreetName", street) : null,
        party.BuildingNumber is { } building ? Cb("BuildingNumber", building) : null,
        Cb("CitySubdivisionName", party.District),
        Cb("CityName", party.City),
        party.PostalCode is { } zip ? Cb("PostalZone", zip) : null,
        Ca("Country", Cb("Name", party.Country)));

    internal static XElement VatCategory(decimal rate, string? exemptionCode, string? exemptionReason) => Ca("TaxCategory",
        rate == 0 && exemptionCode is not null ? Cb("TaxExemptionReasonCode", exemptionCode) : null,
        rate == 0 && exemptionReason is not null ? Cb("TaxExemptionReason", exemptionReason) : null,
        Ca("TaxScheme", Cb("Name", "KDV"), Cb("TaxTypeCode", "0015")));

    internal static XElement WithholdingCategory(string code, string? name)
        => Ca("TaxCategory", Ca("TaxScheme", Cb("Name", name ?? "KDV TEVKİFAT"), Cb("TaxTypeCode", code)));

    internal static XElement Amount(string name, decimal value, string currency, int digits = 2)
        => new(Cbc + name, new XAttribute("currencyID", currency),
            Math.Round(value, digits, MidpointRounding.AwayFromZero).ToString(digits == 2 ? "0.00" : "0.00######", CultureInfo.InvariantCulture));

    internal static string Number(decimal value) => value.ToString("0.########", CultureInfo.InvariantCulture);
    internal static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static XElement Cb(string name, string value) => new(Cbc + name, value);
    internal static XElement Ca(string name, params object?[] content) => new(Cac + name, content);

    internal static string Profile(InvoiceProfile profile) => profile switch
    {
        InvoiceProfile.Basic => "TEMELFATURA",
        InvoiceProfile.Commercial => "TICARIFATURA",
        _ => "EARSIVFATURA"
    };

    internal static string Type(InvoiceType type) => type switch
    {
        InvoiceType.Sale => "SATIS",
        InvoiceType.Return => "IADE",
        InvoiceType.Withholding => "TEVKIFAT",
        InvoiceType.Exemption => "ISTISNA",
        InvoiceType.SpecialBase => "OZELMATRAH",
        _ => "IHRACKAYITLI"
    };
}

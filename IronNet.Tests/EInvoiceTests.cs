using System.Xml.Linq;
using IronNet.EInvoice;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IronNet.Tests;

// IronNet.Tests has its own Invoice types (other tests); EInvoiceModel names the e-invoice ones.
using EInvoiceModel = IronNet.EInvoice;

public class EInvoiceTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    private static readonly InvoiceParty Seller = new()
    {
        TaxNumber = "1234567890", Name = "IronNet Yazılım A.Ş.", TaxOffice = "Kadıköy", Street = "Bağdat Cad.", BuildingNumber = "10",
        District = "Kadıköy", City = "İstanbul", PostalCode = "34710", Email = "fatura@ironnet.example", MersisNumber = "0123456789000015"
    };

    private static readonly InvoiceParty Company = new()
    {
        TaxNumber = "9876543210", Name = "Örnek Ticaret Ltd. Şti.", TaxOffice = "Çankaya", District = "Çankaya", City = "Ankara"
    };

    private static readonly InvoiceParty Person = new()
    {
        TaxNumber = "10000000146", FirstName = "Ayşe", LastName = "Yılmaz", District = "Konak", City = "İzmir", Email = "ayse@example.com"
    };

    private static EInvoiceModel.Invoice Sale(InvoiceParty buyer, InvoiceProfile profile = InvoiceProfile.Basic, IReadOnlyList<EInvoiceModel.InvoiceLine>? lines = null,
        InvoiceType type = InvoiceType.Sale, string number = "IRN2026000000001") => new()
    {
        Number = number,
        Uuid = Guid.Parse("3f2b8c5e-1a2b-4c3d-9e8f-0a1b2c3d4e5f"),
        IssueDate = new DateOnly(2026, 12, 18),
        IssueTime = new TimeOnly(14, 30),
        Profile = profile,
        Type = type,
        Seller = Seller,
        Buyer = buyer,
        Notes = ["YALNIZ BİN İKİ YÜZ YETMİŞ ÜÇ TÜRK LİRASI"],
        Lines = lines ??
        [
            new EInvoiceModel.InvoiceLine { Name = "Yazılım lisansı", Quantity = 2, UnitPrice = 500, VatRate = 20, DiscountPercent = 10, SellerItemCode = "LIC-1" },
            new EInvoiceModel.InvoiceLine { Name = "Kitap", Quantity = 3, UnitPrice = 33.333m, VatRate = 10 },
            new EInvoiceModel.InvoiceLine { Name = "Ekmek", Quantity = 1, UnitPrice = 50, VatRate = 1, UnitCode = "KGM" }
        ]
    };

    [Fact]
    public void Totals_round_per_line()
    {
        var t = InvoiceTotals.Of(Sale(Company));
        Assert.Equal(1000m, t.Lines[0].Gross);
        Assert.Equal(100m, t.Lines[0].Discount);
        Assert.Equal(900m, t.Lines[0].Net);
        Assert.Equal(180m, t.Lines[0].Vat);
        Assert.Equal(100m, t.Lines[1].Net);       // 3 × 33.333 = 99.999 → 100.00
        Assert.Equal(10m, t.Lines[1].Vat);
        Assert.Equal(0.5m, t.Lines[2].Vat);

        Assert.Equal(1150m, t.LineExtension);       // before discounts
        Assert.Equal(100m, t.Discounts);
        Assert.Equal(1050m, t.TaxExclusive);
        Assert.Equal(190.5m, t.VatTotal);
        Assert.Equal(1240.5m, t.TaxInclusive);
        Assert.Equal(1240.5m, t.Payable);
        Assert.Equal([20m, 10m, 1m], t.Vat.Select(v => v.Rate));
    }

    [Fact]
    public void Writes_UBL_TR_in_schema_order()
    {
        var xml = UblWriter.ToXml(Sale(Company));
        var root = xml.Root!;
        Assert.Equal("urn:oasis:names:specification:ubl:schema:xsd:Invoice-2", root.Name.NamespaceName);

        string[] order =
        [
            "UBLExtensions", "UBLVersionID", "CustomizationID", "ProfileID", "ID", "CopyIndicator", "UUID", "IssueDate", "IssueTime",
            "InvoiceTypeCode", "Note", "DocumentCurrencyCode", "LineCountNumeric", "Signature", "AccountingSupplierParty",
            "AccountingCustomerParty", "TaxTotal", "LegalMonetaryTotal", "InvoiceLine", "InvoiceLine", "InvoiceLine"
        ];
        Assert.Equal(order, root.Elements().Select(e => e.Name.LocalName));

        Assert.Equal("TR1.2", root.Element(Cbc + "CustomizationID")!.Value);
        Assert.Equal("TEMELFATURA", root.Element(Cbc + "ProfileID")!.Value);
        Assert.Equal("SATIS", root.Element(Cbc + "InvoiceTypeCode")!.Value);
        Assert.Equal("3F2B8C5E-1A2B-4C3D-9E8F-0A1B2C3D4E5F", root.Element(Cbc + "UUID")!.Value);
        Assert.Equal("14:30:00", root.Element(Cbc + "IssueTime")!.Value);
        Assert.Equal("3", root.Element(Cbc + "LineCountNumeric")!.Value);

        var supplier = root.Element(Cac + "AccountingSupplierParty")!.Element(Cac + "Party")!;
        var ids = supplier.Elements(Cac + "PartyIdentification").Select(p => p.Element(Cbc + "ID")!).ToList();
        Assert.Equal(["VKN", "MERSISNO"], ids.Select(i => i.Attribute("schemeID")!.Value));
        Assert.Equal("Kadıköy", supplier.Element(Cac + "PartyTaxScheme")!.Element(Cac + "TaxScheme")!.Element(Cbc + "Name")!.Value);
        Assert.Equal(["PartyIdentification", "PartyName", "PostalAddress", "PartyTaxScheme", "Contact"],
            supplier.Elements().Select(e => e.Name.LocalName).Distinct());

        var tax = root.Element(Cac + "TaxTotal")!;
        Assert.Equal("190.50", tax.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("TRY", tax.Element(Cbc + "TaxAmount")!.Attribute("currencyID")!.Value);
        Assert.Equal("0015", tax.Descendants(Cbc + "TaxTypeCode").First().Value);

        var money = root.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal(["1150.00", "1050.00", "1240.50", "100.00", "1240.50"], money.Elements().Select(e => e.Value));

        var line = root.Elements(Cac + "InvoiceLine").First();
        Assert.Equal(["ID", "InvoicedQuantity", "LineExtensionAmount", "AllowanceCharge", "TaxTotal", "Item", "Price"],
            line.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("C62", line.Element(Cbc + "InvoicedQuantity")!.Attribute("unitCode")!.Value);
        Assert.Equal("0.1", line.Element(Cac + "AllowanceCharge")!.Element(Cbc + "MultiplierFactorNumeric")!.Value);
        Assert.Equal("33.333", root.Elements(Cac + "InvoiceLine").ElementAt(1).Element(Cac + "Price")!.Element(Cbc + "PriceAmount")!.Value);
        Assert.Equal("#Signature_IRN2026000000001", root.Descendants(Cbc + "URI").Single().Value);

        string bytes = System.Text.Encoding.UTF8.GetString(UblWriter.ToBytes(Sale(Company)));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", bytes);
        Assert.Contains("Örnek Ticaret", bytes);
    }

    [Fact]
    public void Archive_invoice_for_a_person()
    {
        var root = UblWriter.ToXml(Sale(Person, InvoiceProfile.Archive)).Root!;
        Assert.Equal("EARSIVFATURA", root.Element(Cbc + "ProfileID")!.Value);
        var send = root.Element(Cac + "AdditionalDocumentReference")!;
        Assert.Equal("ELEKTRONIK", send.Element(Cbc + "ID")!.Value);
        Assert.Equal("SEND_TYPE", send.Element(Cbc + "DocumentTypeCode")!.Value);

        var buyer = root.Element(Cac + "AccountingCustomerParty")!.Element(Cac + "Party")!;
        Assert.Equal("TCKN", buyer.Element(Cac + "PartyIdentification")!.Element(Cbc + "ID")!.Attribute("schemeID")!.Value);
        Assert.Null(buyer.Element(Cac + "PartyName"));
        Assert.Equal("Yılmaz", buyer.Element(Cac + "Person")!.Element(Cbc + "FamilyName")!.Value);
    }

    [Fact]
    public void Withholding_exemption_return_and_foreign_currency()
    {
        var withholding = Sale(Company, type: InvoiceType.Withholding, lines:
        [
            new EInvoiceModel.InvoiceLine { Name = "Temizlik hizmeti", Quantity = 1, UnitPrice = 1000, VatRate = 20, UnitCode = "HUR", Withholding = new Withholding("616", 50) }
        ]);
        var t = InvoiceTotals.Of(withholding);
        Assert.Equal(200m, t.VatTotal);
        Assert.Equal(100m, t.WithheldTotal);
        Assert.Equal(1100m, t.Payable);
        var root = UblWriter.ToXml(withholding).Root!;
        Assert.Equal("TEVKIFAT", root.Element(Cbc + "InvoiceTypeCode")!.Value);
        var w = root.Element(Cac + "WithholdingTaxTotal")!;
        Assert.Equal("100.00", w.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("616", w.Descendants(Cbc + "TaxTypeCode").Single().Value);
        Assert.Equal("1100.00", root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
        Assert.Empty(InvoiceChecks.Validate(withholding));

        var exempt = Sale(Company, type: InvoiceType.Exemption, lines:
            [new EInvoiceModel.InvoiceLine { Name = "İhracat", Quantity = 1, UnitPrice = 100, VatRate = 0, ExemptionCode = "301", ExemptionReason = "11/1-a Mal ihracatı" }]);
        var category = UblWriter.ToXml(exempt).Root!.Element(Cac + "TaxTotal")!.Descendants(Cac + "TaxCategory").Single();
        Assert.Equal("301", category.Element(Cbc + "TaxExemptionReasonCode")!.Value);
        Assert.Empty(InvoiceChecks.Validate(exempt));

        var refund = new EInvoiceModel.Invoice
        {
            Number = "IRN2026000000002", IssueDate = new DateOnly(2026, 12, 20), Type = InvoiceType.Return, Seller = Seller, Buyer = Company,
            ReturnOf = ("ABC2026000000777", new DateOnly(2026, 12, 1)),
            Lines = [new EInvoiceModel.InvoiceLine { Name = "İade", Quantity = 1, UnitPrice = 10, VatRate = 20 }]
        };
        var reference = UblWriter.ToXml(refund).Root!.Element(Cac + "BillingReference")!;
        Assert.Equal("ABC2026000000777", reference.Descendants(Cbc + "ID").Single().Value);

        var dollars = new EInvoiceModel.Invoice
        {
            Number = "IRN2026000000003", IssueDate = new DateOnly(2026, 12, 18), Currency = "USD", ExchangeRate = 40.1234m,
            Seller = Seller, Buyer = Company, Lines = [new EInvoiceModel.InvoiceLine { Name = "Danışmanlık", Quantity = 1, UnitPrice = 100, VatRate = 20 }]
        };
        var usd = UblWriter.ToXml(dollars).Root!;
        Assert.Equal("USD", usd.Element(Cbc + "DocumentCurrencyCode")!.Value);
        Assert.Equal("40.1234", usd.Element(Cac + "PricingExchangeRate")!.Element(Cbc + "CalculationRate")!.Value);
        Assert.Equal("USD", usd.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Attribute("currencyID")!.Value);
    }

    [Fact]
    public void Checks_find_what_GIB_would_refuse()
    {
        Assert.Empty(InvoiceChecks.Validate(Sale(Company)));

        var bad = new EInvoiceModel.Invoice
        {
            Number = "IRN2025000000001", IssueDate = new DateOnly(2026, 1, 2), Type = InvoiceType.Return, Currency = "EUR",
            Seller = new InvoiceParty { TaxNumber = "123", District = "", City = "Ankara" },
            Buyer = new InvoiceParty { TaxNumber = "11111111111", District = "Konak", City = "İzmir" },
            Lines =
            [
                new EInvoiceModel.InvoiceLine { Name = "", Quantity = 0, UnitPrice = 10, VatRate = 18 },
                new EInvoiceModel.InvoiceLine { Name = "Muaf", Quantity = 1, UnitPrice = 10, VatRate = 0 },
                new EInvoiceModel.InvoiceLine { Name = "Tevkifat", Quantity = 1, UnitPrice = 10, VatRate = 20, Withholding = new Withholding("601", 40) }
            ]
        };
        var errors = InvoiceChecks.Validate(bad);
        string[] expected =
        [
            "Number: the year", "Seller.TaxNumber", "Seller.Name", "Seller.District", "Seller.TaxOffice", "Buyer: a person",
            "ExchangeRate", "Lines[0].Name", "Lines[0].Quantity", "Lines[0].VatRate", "Lines[1].ExemptionCode",
            "Lines[2].Withholding: the invoice type", "ReturnOf", "11111111111"
        ];
        foreach (string e in expected) Assert.Contains(errors, x => x.Contains(e));
    }

    [Fact]
    public void Invoice_numbers()
    {
        Assert.Equal("ABC2026000000042", InvoiceNumbers.Format("abc", 2026, 42));
        Assert.True(InvoiceNumbers.TryParse("ABC2026000000042", out var series, out var year, out var seq));
        Assert.Equal(("ABC", 2026, 42L), (series, year, seq));
        Assert.False(InvoiceNumbers.TryParse("ABC2026000000000", out _, out _, out _));
        Assert.False(InvoiceNumbers.TryParse("AB2026000000001", out _, out _, out _));
        Assert.Throws<ArgumentException>(() => InvoiceNumbers.Format("AB", 2026, 1));
    }

    [Fact]
    public async Task Service_routes_e_Fatura_and_e_Arsiv()
    {
        var services = new ServiceCollection().AddIronNetEInvoice(inMemory: true);
        await using var sp = services.BuildServiceProvider();
        var provider = sp.GetRequiredService<InMemoryEInvoiceProvider>().Register("9876543210", "Örnek Ticaret", "urn:mail:defaultpk@ornek.com");
        using var scope = sp.CreateScope();
        var invoices = scope.ServiceProvider.GetRequiredService<IEInvoiceService>();

        Assert.Equal(InvoiceProfile.Basic, await invoices.ProfileForAsync(Company));
        Assert.Equal(InvoiceProfile.Commercial, await invoices.ProfileForAsync(Company, commercial: true));
        Assert.Equal(InvoiceProfile.Archive, await invoices.ProfileForAsync(Person));

        var sent = await invoices.SendAsync(Sale(Company));
        Assert.Equal(EInvoiceStatus.Sent, sent.Status);
        Assert.Equal("urn:mail:defaultpk@ornek.com", provider.Sent.Single().RecipientAlias);
        Assert.Equal(EInvoiceStatus.Sent, (await provider.GetStatusAsync(sent.Uuid))!.Status);

        // GİB refuses an e-Arşiv invoice to a registered user and an e-Fatura to anyone else.
        await Assert.ThrowsAsync<InvalidInvoiceException>(() => invoices.SendAsync(Sale(Company, InvoiceProfile.Archive, number: "IRN2026000000005")));
        await Assert.ThrowsAsync<InvalidInvoiceException>(() => invoices.SendAsync(Sale(Person, number: "IRN2026000000006")));

        var archive = await invoices.SendAsync(new EInvoiceModel.Invoice
        {
            Number = "IRN2026000000007", IssueDate = new DateOnly(2026, 12, 18), Profile = InvoiceProfile.Archive,
            Seller = Seller, Buyer = Person, Lines = [new EInvoiceModel.InvoiceLine { Name = "Kitap", Quantity = 1, UnitPrice = 100, VatRate = 10 }]
        });
        Assert.Equal(EInvoiceStatus.Sent, archive.Status);

        var duplicate = await invoices.SendAsync(Sale(Company));
        Assert.Equal(EInvoiceStatus.Failed, duplicate.Status);

        var invalid = Assert.Throws<InvalidInvoiceException>(() => invoices.Prepare(Sale(Company, lines: [])));
        Assert.Contains(invalid.Errors, e => e.StartsWith("Lines:"));
        Assert.Equal(400, invalid.StatusCode);
    }
}

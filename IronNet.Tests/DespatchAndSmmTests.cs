using System.Xml.Linq;
using IronNet.EInvoice;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IronNet.Tests;

public class DespatchAndSmmTests
{
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    private static readonly InvoiceParty Supplier = new()
    {
        TaxNumber = "1234567890", Name = "IronNet Yazılım A.Ş.", TaxOffice = "Kadıköy", Street = "Bağdat Cad.", BuildingNumber = "10",
        District = "Kadıköy", City = "İstanbul", PostalCode = "34710"
    };

    private static readonly InvoiceParty Customer = new()
    {
        TaxNumber = "9876543210", Name = "Örnek Ticaret Ltd. Şti.", TaxOffice = "Çankaya", Street = "Atatürk Blv. 5",
        District = "Çankaya", City = "Ankara", PostalCode = "06420"
    };

    internal static DespatchAdvice Waybill(Action<List<Driver>>? drivers = null, InvoiceParty? carrier = null, string? plate = "34ABC123")
    {
        var list = new List<Driver> { new("Mehmet", "Kaya", "10000000146") };
        drivers?.Invoke(list);
        return new DespatchAdvice
        {
            Number = "IRS2026000000001",
            Uuid = Guid.Parse("6a1d3f00-2b3c-4d5e-8f90-112233445566"),
            IssueDate = new DateOnly(2026, 12, 18),
            DespatchDate = new DateOnly(2026, 12, 18),
            DespatchTime = new TimeOnly(9, 30),
            Supplier = Supplier,
            Customer = Customer,
            Plate = plate,
            TrailerPlate = "34DRS01",
            Drivers = list,
            Carrier = carrier,
            OrderNumber = "SIP-1042",
            Lines =
            [
                new DespatchLine { Name = "Sunucu kabini", Quantity = 2, SellerItemCode = "KBN-42", UnitPrice = 12500 },
                new DespatchLine { Name = "Kablo", Quantity = 150, UnitCode = "MTR", UnitPrice = 12.4m }
            ]
        };
    }

    internal static FreelanceReceipt Receipt(InvoiceParty? client = null, decimal vatWithholding = 0) => new()
    {
        Number = "SMM2026000000001",
        Uuid = Guid.Parse("7b2e4a11-3c4d-4e5f-9a01-223344556677"),
        IssueDate = new DateOnly(2026, 12, 18),
        Issuer = new InvoiceParty
        {
            TaxNumber = "10000000146", FirstName = "Ayşe", LastName = "Yılmaz", TaxOffice = "Konak", District = "Konak", City = "İzmir"
        },
        Client = client ?? Customer,
        VatWithholdingPercent = vatWithholding,
        Lines = [new FreelanceReceiptLine { Name = "Danışmanlık hizmeti", Gross = 10_000 }]
    };

    [Fact]
    public void Waybill_is_a_temelirsaliye_with_shipment_drivers_and_lines()
    {
        var xml = DespatchWriter.ToXml(Waybill()).Root!;
        Assert.Equal("DespatchAdvice", xml.Name.LocalName);
        Assert.Equal("TEMELIRSALIYE", xml.Element(Cbc + "ProfileID")!.Value);
        Assert.Equal("SEVK", xml.Element(Cbc + "DespatchAdviceTypeCode")!.Value);
        Assert.Equal("6A1D3F00-2B3C-4D5E-8F90-112233445566", xml.Element(Cbc + "UUID")!.Value);
        var shipment = xml.Element(Cac + "Shipment")!;
        Assert.Equal("26860.00", shipment.Element(Cac + "GoodsItem")!.Element(Cbc + "ValueAmount")!.Value);
        Assert.Equal("34ABC123", shipment.Descendants(Cbc + "LicensePlateID").Single().Value);
        Assert.Equal("PLAKA", shipment.Descendants(Cbc + "LicensePlateID").Single().Attribute("schemeID")!.Value);
        Assert.Equal("10000000146", shipment.Descendants(Cbc + "NationalityID").Single().Value);
        var delivery = shipment.Element(Cac + "Delivery")!;
        Assert.Equal("06420", delivery.Element(Cac + "DeliveryAddress")!.Element(Cbc + "PostalZone")!.Value);
        Assert.Equal("2026-12-18", delivery.Descendants(Cbc + "ActualDespatchDate").Single().Value);
        Assert.Equal("09:30:00", delivery.Descendants(Cbc + "ActualDespatchTime").Single().Value);
        Assert.Equal("DORSEPLAKA", shipment.Descendants(Cbc + "ID").Single(e => e.Value == "34DRS01").Attribute("schemeID")!.Value);
        // UBL's order: parties, then the shipment, then the lines.
        Assert.Equal(["Signature", "DespatchSupplierParty", "DeliveryCustomerParty", "Shipment", "DespatchLine", "DespatchLine"],
            xml.Elements().Where(e => e.Name.Namespace == Cac && e.Name.LocalName != "OrderReference").Select(e => e.Name.LocalName));
        var cable = xml.Elements(Cac + "DespatchLine").Last();
        Assert.Equal("MTR", cable.Element(Cbc + "DeliveredQuantity")!.Attribute("unitCode")!.Value);
        Assert.Equal("1860.00", cable.Descendants(Cbc + "LineExtensionAmount").Single().Value);
    }

    [Fact]
    public void Waybill_checks_follow_gib_rules()
    {
        Assert.Empty(DespatchChecks.Validate(Waybill()));
        Assert.Empty(DespatchChecks.Validate(Waybill(d => d.Clear(), carrier: Supplier, plate: null)));
        var errors = DespatchChecks.Validate(Waybill(d => { d.Clear(); d.Add(new Driver("", "Kaya", "123")); }, plate: null));
        Assert.Contains(errors, e => e.StartsWith("Drivers[0]:"));
        Assert.Contains(errors, e => e.StartsWith("Drivers[0].Tckn"));
        Assert.Contains(errors, e => e.StartsWith("Plate:"));
        Assert.Contains(DespatchChecks.Validate(Waybill(d => d.Clear(), plate: null)), e => e.StartsWith("Drivers: give"));

        var noPostal = new DespatchAdvice
        {
            Number = "IRS2025000000001", IssueDate = new DateOnly(2026, 12, 18), DespatchDate = new DateOnly(2026, 12, 17),
            Supplier = Supplier, Customer = new InvoiceParty { TaxNumber = "9876543210", Name = "X", District = "Çankaya", City = "Ankara", PostalCode = "99000" },
            Carrier = Supplier, Lines = []
        };
        var all = DespatchChecks.Validate(noPostal);
        Assert.Contains(all, e => e.StartsWith("Number: the year"));
        Assert.Contains(all, e => e.StartsWith("Customer.PostalCode"));
        Assert.Contains(all, e => e.StartsWith("DespatchDate"));
        Assert.Contains(all, e => e.StartsWith("Lines:"));
    }

    [Fact]
    public async Task Waybills_go_only_to_registered_users()
    {
        var services = new ServiceCollection().AddIronNetEDespatch(inMemory: true).BuildServiceProvider();
        var despatches = services.GetRequiredService<IEDespatchService>();
        await Assert.ThrowsAsync<InvalidInvoiceException>(() => despatches.SendAsync(Waybill()));

        var memory = services.GetRequiredService<InMemoryEDespatchProvider>().Register("9876543210", "ÖRNEK", "urn:mail:irsaliyepk@ornek.com");
        var sent = await despatches.SendAsync(Waybill());
        Assert.Equal(EInvoiceStatus.Sent, sent.Status);
        Assert.Equal("urn:mail:irsaliyepk@ornek.com", memory.Sent.Single().RecipientAlias);
        Assert.Equal(EInvoiceStatus.Failed, (await despatches.SendAsync(Waybill())).Status);
    }

    [Fact]
    public void Freelance_receipt_withholds_income_tax_from_companies_and_not_from_people()
    {
        var company = FreelanceReceiptTotals.Of(Receipt());
        Assert.Equal(10_000m, company.Gross);
        Assert.Equal(2_000m, company.IncomeTaxWithheld);
        Assert.Equal(2_000m, company.Vat);
        Assert.Equal(10_000m, company.NetPaid);

        var person = FreelanceReceiptTotals.Of(Receipt(new InvoiceParty { TaxNumber = "11111111110", FirstName = "Ali", LastName = "Demir", District = "Konak", City = "İzmir" }));
        Assert.Equal(0m, person.IncomeTaxWithheld);
        Assert.Equal(12_000m, person.NetPaid);

        var withheld = FreelanceReceiptTotals.Of(Receipt(vatWithholding: 50));
        Assert.Equal(1_000m, withheld.VatWithheld);
        Assert.Equal(9_000m, withheld.NetPaid);
    }

    [Fact]
    public void Freelance_receipt_is_an_earsivbelge_with_stopaj_in_the_tax_total()
    {
        var xml = FreelanceReceiptWriter.ToXml(Receipt(vatWithholding: 50)).Root!;
        Assert.Equal("EARSIVBELGE", xml.Element(Cbc + "ProfileID")!.Value);
        Assert.Equal("SERBESTMESLEKMAKBUZU", xml.Element(Cbc + "InvoiceTypeCode")!.Value);
        Assert.Equal(["SendingType", "CalculationType"], xml.Elements(Cac + "AdditionalDocumentReference").Select(r => r.Element(Cbc + "DocumentType")!.Value));
        Assert.Equal("BRUT", xml.Elements(Cac + "AdditionalDocumentReference").Last().Element(Cbc + "DocumentTypeCode")!.Value);
        var tax = xml.Element(Cac + "TaxTotal")!;
        Assert.Equal("4000.00", tax.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal(["0003", "0015"], tax.Descendants(Cbc + "TaxTypeCode").Select(c => c.Value));
        Assert.Equal("9015", xml.Element(Cac + "WithholdingTaxTotal")!.Descendants(Cbc + "TaxTypeCode").Single().Value);
        var money = xml.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal("12000.00", money.Element(Cbc + "TaxInclusiveAmount")!.Value);
        Assert.Equal("9000.00", money.Element(Cbc + "PayableAmount")!.Value);
        Assert.Equal("Ayşe", xml.Element(Cac + "AccountingSupplierParty")!.Descendants(Cbc + "FirstName").Single().Value);
    }

    [Fact]
    public async Task Freelance_receipts_are_checked_before_sending()
    {
        var services = new ServiceCollection().AddIronNetESmm(inMemory: true).BuildServiceProvider();
        var smm = services.GetRequiredService<IESmmService>();
        Assert.Equal(EInvoiceStatus.Sent, (await smm.SendAsync(Receipt())).Status);
        Assert.Single(services.GetRequiredService<InMemoryESmmProvider>().Sent);

        var bad = new FreelanceReceipt
        {
            Number = "SMM2026000000002", IssueDate = new DateOnly(2026, 12, 18), Issuer = new InvoiceParty { TaxNumber = "9876543210", Name = "X", District = "Çankaya", City = "Ankara" },
            Client = Customer, Lines = [new FreelanceReceiptLine { Name = "", Gross = 0, VatRate = 18 }]
        };
        var error = await Assert.ThrowsAsync<InvalidInvoiceException>(() => smm.SendAsync(bad));
        Assert.Contains(error.Errors, e => e.StartsWith("Issuer.TaxOffice"));
        Assert.Contains(error.Errors, e => e.StartsWith("Lines[0].VatRate"));
        Assert.Contains(error.Errors, e => e.StartsWith("Lines[0].Gross"));
    }
}

using System.Collections.Concurrent;
using System.Globalization;
using System.Xml.Linq;
using static IronNet.EInvoice.UblWriter;

namespace IronNet.EInvoice;

/// <summary>A driver on the waybill (şoför): name and TCKN.</summary>
public sealed record Driver(string FirstName, string LastName, string Tckn);

public sealed class DespatchLine
{
    public required string Name { get; init; }
    public required decimal Quantity { get; init; }
    /// <summary>UN/ECE code: C62 piece, KGM kilogram, LTR litre, MTR metre…</summary>
    public string UnitCode { get; init; } = "C62";
    public string? SellerItemCode { get; init; }
    /// <summary>Optional: the goods' value per unit, printed on the waybill.</summary>
    public decimal? UnitPrice { get; init; }
}

/// <summary>An e-İrsaliye (UBL-TR DespatchAdvice, TEMELIRSALIYE / SEVK): goods leaving the warehouse.</summary>
public sealed class DespatchAdvice
{
    /// <summary>16 characters like an invoice number ("IRS2026000000001"); its own series.</summary>
    public required string Number { get; init; }
    public Guid Uuid { get; init; } = Guid.NewGuid();
    public required DateOnly IssueDate { get; init; }
    public TimeOnly IssueTime { get; init; } = new(12, 0);
    /// <summary>When the goods leave; GİB requires it.</summary>
    public required DateOnly DespatchDate { get; init; }
    public TimeOnly DespatchTime { get; init; } = new(12, 0);
    public required InvoiceParty Supplier { get; init; }
    public required InvoiceParty Customer { get; init; }
    /// <summary>Where the goods go; the customer's address when null. Needs district, city and a valid postal code.</summary>
    public InvoiceParty? DeliveryAddress { get; init; }
    /// <summary>Vehicle plate ("34ABC123"); with own vehicles give <see cref="Drivers"/>.</summary>
    public string? Plate { get; init; }
    public string? TrailerPlate { get; init; }
    public IReadOnlyList<Driver> Drivers { get; init; } = [];
    /// <summary>The cargo company or carrier when the goods do not travel with your own driver.</summary>
    public InvoiceParty? Carrier { get; init; }
    public required IReadOnlyList<DespatchLine> Lines { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
    public string? OrderNumber { get; init; }
    public DateOnly? OrderDate { get; init; }
    public string Currency { get; init; } = "TRY";
}

/// <summary>A checked waybill with its UBL-TR XML.</summary>
public sealed class EDespatchDocument
{
    public required DespatchAdvice Despatch { get; init; }
    public required byte[] Xml { get; init; }
    /// <summary>The customer's e-İrsaliye inbox.</summary>
    public string? RecipientAlias { get; init; }
}

public static class DespatchWriter
{
    private static readonly XNamespace Desp = "urn:oasis:names:specification:ubl:schema:xsd:DespatchAdvice-2";

    public static XDocument ToXml(DespatchAdvice despatch)
    {
        var delivery = despatch.DeliveryAddress ?? despatch.Customer;
        decimal? value = despatch.Lines.All(l => l.UnitPrice is not null) ? despatch.Lines.Sum(l => l.Quantity * l.UnitPrice!.Value) : null;
        var root = new XElement(Desp + "DespatchAdvice",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
            new XAttribute(Xsi + "schemaLocation", "urn:oasis:names:specification:ubl:schema:xsd:DespatchAdvice-2 UBL-DespatchAdvice-2.1.xsd"),
            Extensions(),
            Cb("UBLVersionID", "2.1"),
            Cb("CustomizationID", "TR1.2.1"),
            Cb("ProfileID", "TEMELIRSALIYE"),
            Cb("ID", despatch.Number),
            Cb("CopyIndicator", "false"),
            Cb("UUID", despatch.Uuid.ToString().ToUpperInvariant()),
            Cb("IssueDate", Date(despatch.IssueDate)),
            Cb("IssueTime", Time(despatch.IssueTime)),
            Cb("DespatchAdviceTypeCode", "SEVK"),
            despatch.Notes.Select(n => Cb("Note", n)),
            Cb("LineCountNumeric", despatch.Lines.Count.ToString(CultureInfo.InvariantCulture)),
            despatch.OrderNumber is { } order ? Ca("OrderReference", Cb("ID", order), Cb("IssueDate", Date(despatch.OrderDate ?? despatch.IssueDate))) : null,
            Signature(despatch.Supplier, despatch.Number),
            Ca("DespatchSupplierParty", Party(despatch.Supplier)),
            Ca("DeliveryCustomerParty", Party(despatch.Customer)),
            Ca("Shipment",
                Cb("ID", "1"),
                value is { } total ? Ca("GoodsItem", Amount("ValueAmount", total, despatch.Currency)) : null,
                despatch.Plate is not null || despatch.Drivers.Count > 0
                    ? Ca("ShipmentStage",
                        despatch.Plate is { } plate
                            ? Ca("TransportMeans", Ca("RoadTransport", new XElement(Cbc + "LicensePlateID", new XAttribute("schemeID", "PLAKA"), plate)))
                            : null,
                        despatch.Drivers.Select(d => Ca("DriverPerson", Cb("FirstName", d.FirstName), Cb("FamilyName", d.LastName),
                            Cb("Title", "Şoför"), Cb("NationalityID", d.Tckn))))
                    : null,
                Ca("Delivery",
                    new XElement(Cac + "DeliveryAddress", Address(delivery).Elements()),
                    despatch.Carrier is { } carrier
                        ? Ca("CarrierParty",
                            Ca("PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", carrier.Scheme), carrier.TaxNumber)),
                            Ca("PartyName", Cb("Name", carrier.DisplayName)),
                            Address(carrier))
                        : null,
                    Ca("Despatch", Cb("ActualDespatchDate", Date(despatch.DespatchDate)), Cb("ActualDespatchTime", Time(despatch.DespatchTime)))),
                despatch.TrailerPlate is { } trailer
                    ? Ca("TransportHandlingUnit", Ca("TransportEquipment", new XElement(Cbc + "ID", new XAttribute("schemeID", "DORSEPLAKA"), trailer)))
                    : null),
            despatch.Lines.Select((line, i) => Ca("DespatchLine",
                Cb("ID", (i + 1).ToString(CultureInfo.InvariantCulture)),
                new XElement(Cbc + "DeliveredQuantity", new XAttribute("unitCode", line.UnitCode), Number(line.Quantity)),
                Ca("OrderLineReference", Cb("LineID", (i + 1).ToString(CultureInfo.InvariantCulture))),
                Ca("Item", Cb("Name", line.Name), line.SellerItemCode is { } code ? Ca("SellersItemIdentification", Cb("ID", code)) : null),
                line.UnitPrice is { } price
                    ? Ca("Shipment", Cb("ID", ""), Ca("GoodsItem", Ca("InvoiceLine",
                        Cb("ID", ""),
                        Cb("InvoicedQuantity", Number(line.Quantity)),
                        Amount("LineExtensionAmount", line.Quantity * price, despatch.Currency),
                        Ca("Item", Cb("Name", "")),
                        Ca("Price", Amount("PriceAmount", price, despatch.Currency, digits: 8)))))
                    : null)));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    public static byte[] ToBytes(DespatchAdvice despatch) => Bytes(ToXml(despatch));

    private static string Time(TimeOnly time) => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
}

public static class DespatchChecks
{
    /// <summary>GİB's rules for TEMELIRSALIYE, as "Field: what is wrong"; empty when the waybill can be sent.</summary>
    public static IReadOnlyList<string> Validate(DespatchAdvice despatch)
    {
        var errors = new List<string>();
        if (!InvoiceNumbers.TryParse(despatch.Number, out _, out int year, out _))
            errors.Add("Number: must be 3 characters, a 4-digit year and a 9-digit sequence (IRS2026000000001).");
        else if (year != despatch.IssueDate.Year)
            errors.Add("Number: the year must be the issue date's year.");
        InvoiceChecks.Party(errors, "Supplier", despatch.Supplier);
        InvoiceChecks.Party(errors, "Customer", despatch.Customer);

        var delivery = despatch.DeliveryAddress ?? despatch.Customer;
        string at = despatch.DeliveryAddress is null ? "Customer" : "DeliveryAddress";
        if (string.IsNullOrWhiteSpace(delivery.District)) errors.Add($"{at}.District: the delivery address needs a district.");
        if (string.IsNullOrWhiteSpace(delivery.City)) errors.Add($"{at}.City: the delivery address needs a city.");
        if (delivery.PostalCode is not { Length: 5 } zip || !zip.All(char.IsAsciiDigit) || int.Parse(zip[..2], CultureInfo.InvariantCulture) is < 1 or > 81)
            errors.Add($"{at}.PostalCode: the delivery address needs a 5-digit Turkish postal code.");

        if (despatch.Drivers.Count == 0 && despatch.Carrier is null)
            errors.Add("Drivers: give at least one driver (with Plate) or a Carrier.");
        for (int i = 0; i < despatch.Drivers.Count; i++)
        {
            var d = despatch.Drivers[i];
            if (string.IsNullOrWhiteSpace(d.FirstName) || string.IsNullOrWhiteSpace(d.LastName)) errors.Add($"Drivers[{i}]: needs a first and last name.");
            if (d.Tckn is not { Length: 11 } || !d.Tckn.All(char.IsAsciiDigit)) errors.Add($"Drivers[{i}].Tckn: must be 11 digits.");
        }
        if (despatch.Drivers.Count > 0 && string.IsNullOrWhiteSpace(despatch.Plate)) errors.Add("Plate: is required when the goods travel with a driver.");
        if (despatch.DespatchDate < despatch.IssueDate) errors.Add("DespatchDate: cannot be before the issue date.");

        if (despatch.Lines.Count == 0) errors.Add("Lines: at least one line is required.");
        for (int i = 0; i < despatch.Lines.Count; i++)
        {
            var line = despatch.Lines[i];
            if (string.IsNullOrWhiteSpace(line.Name)) errors.Add($"Lines[{i}].Name: is required.");
            if (line.Quantity <= 0) errors.Add($"Lines[{i}].Quantity: must be positive.");
            if (string.IsNullOrWhiteSpace(line.UnitCode)) errors.Add($"Lines[{i}].UnitCode: is required.");
        }
        return errors;
    }
}

/// <summary>The integrator side of e-İrsaliye: user list, sending, status. Implement it for yours.</summary>
public interface IEDespatchProvider
{
    /// <summary>The registered e-İrsaliye user with this VKN/TCKN, or null.</summary>
    Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default);
    Task<EInvoiceSubmission> SendAsync(EDespatchDocument document, CancellationToken cancellationToken = default);
    Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default);
}

public interface IEDespatchService
{
    /// <summary>Checks the waybill and writes its XML; throws <see cref="InvalidInvoiceException"/>.</summary>
    EDespatchDocument Prepare(DespatchAdvice despatch, string? recipientAlias = null);

    /// <summary>
    /// Sends to a registered e-İrsaliye user. Throws <see cref="InvalidInvoiceException"/> when the customer is not
    /// one: then the goods travel with a printed waybill.
    /// </summary>
    Task<EInvoiceSubmission> SendAsync(DespatchAdvice despatch, CancellationToken cancellationToken = default);
}

public sealed class EDespatchService(IEDespatchProvider provider) : IEDespatchService
{
    public EDespatchDocument Prepare(DespatchAdvice despatch, string? recipientAlias = null)
    {
        var errors = DespatchChecks.Validate(despatch);
        if (errors.Count > 0) throw new InvalidInvoiceException(errors);
        return new EDespatchDocument { Despatch = despatch, Xml = DespatchWriter.ToBytes(despatch), RecipientAlias = recipientAlias };
    }

    public async Task<EInvoiceSubmission> SendAsync(DespatchAdvice despatch, CancellationToken cancellationToken = default)
    {
        var recipient = await provider.FindRecipientAsync(despatch.Customer.TaxNumber, cancellationToken)
            ?? throw new InvalidInvoiceException(["Customer: is not an e-İrsaliye user; print a paper waybill instead."]);
        return await provider.SendAsync(Prepare(despatch, recipient.DefaultAlias), cancellationToken);
    }
}

/// <summary>Keeps waybills in memory for development and tests; register customers with <see cref="Register"/>.</summary>
public sealed class InMemoryEDespatchProvider : IEDespatchProvider
{
    private readonly ConcurrentDictionary<string, EInvoiceRecipient> _users = new();
    private readonly ConcurrentDictionary<Guid, (EDespatchDocument Document, EInvoiceSubmission State)> _sent = new();

    public IReadOnlyList<EDespatchDocument> Sent => _sent.Values.Select(v => v.Document).ToList();

    public InMemoryEDespatchProvider Register(string taxNumber, string title, string alias = "urn:mail:irsaliyepk@example.com")
    {
        _users[taxNumber] = new EInvoiceRecipient(taxNumber, title, [alias]);
        return this;
    }

    public Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)
        => Task.FromResult(_users.TryGetValue(taxNumber, out var user) ? user : null);

    public Task<EInvoiceSubmission> SendAsync(EDespatchDocument document, CancellationToken cancellationToken = default)
    {
        var d = document.Despatch;
        if (_sent.ContainsKey(d.Uuid) || _sent.Values.Any(v => v.Document.Despatch.Number == d.Number))
            return Task.FromResult(new EInvoiceSubmission(d.Uuid, d.Number, EInvoiceStatus.Failed, "Duplicate waybill number or UUID."));
        var state = new EInvoiceSubmission(d.Uuid, d.Number, EInvoiceStatus.Sent);
        _sent[d.Uuid] = (document, state);
        return Task.FromResult(state);
    }

    public Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)
        => Task.FromResult(_sent.TryGetValue(uuid, out var entry) ? entry.State : null);
}

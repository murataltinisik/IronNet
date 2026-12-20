using System.Globalization;
using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Shipping;

/// <summary>Bound from "IronNet:Services:Shipping:Yurtici". Test user: YKTEST / YK.</summary>
public sealed class YurticiOptions : IValidatedOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Language { get; set; } = "TR";
    /// <summary>The test service (testws.yurticikargo.com) instead of production.</summary>
    public bool UseTest { get; set; }
    /// <summary>Overrides the service URL.</summary>
    public string? Url { get; set; }

    internal string Endpoint => Url ?? (UseTest
        ? "https://testws.yurticikargo.com/KOPSWebServices/ShippingOrderDispatcherServices"
        : "https://ws.yurticikargo.com/KOPSWebServices/ShippingOrderDispatcherServices");

    public IEnumerable<string> Validate() => new OptionErrors().Required(Username, "Username").Required(Password, "Password");
}

/// <summary>
/// Yurtiçi Kargo KOPS web services (ShippingOrderDispatcherServices): createShipment, cancelShipment and
/// queryShipment by cargoKey. The sender is the account; production needs the server's IP allowed by Yurtiçi.
/// </summary>
public sealed class YurticiCargoProvider(HttpClient http, IOptions<YurticiOptions> options) : ICargoProvider
{
    private static readonly XNamespace Ns = "http://yurticikargo.com.tr/ShippingOrderDispatcherServices";

    public string Name => "yurtici";

    private YurticiOptions O => options.Value;

    // The JAX-WS operations differ: create and cancel take "userLanguage", query takes "wsLanguage".
    private XElement Operation(string name, string languageField, params object[] content)
        => new(Ns + name, new XElement("wsUserName", O.Username), new XElement("wsPassword", O.Password),
            new XElement(languageField, O.Language), content);

    private Task<XElement> Call(XElement operation, CancellationToken ct) => Soap.CallAsync(http, O.Endpoint, "", operation, ct);

    public async Task<ShipmentResult> CreateAsync(ShipmentRequest request, CancellationToken cancellationToken = default)
    {
        var r = request.Receiver;
        bool cod = request.CashOnDelivery is > 0;
        var order = new XElement("ShippingOrderVO",
            new XElement("cargoKey", request.ReferenceKey),
            new XElement("invoiceKey", request.InvoiceNumber ?? request.ReferenceKey),
            new XElement("receiverCustName", CargoText.Cut(r.Name, 200)),
            new XElement("receiverAddress", CargoText.Cut(r.Address, 500)),
            new XElement("receiverPhone1", CargoText.Phone10(r.Phone)),
            new XElement("cityName", CargoText.Cut(r.City, 40)),
            new XElement("townName", CargoText.Cut(r.District, 40)),
            new XElement("cargoCount", request.Pieces),
            new XElement("desi", CargoText.Number(request.Desi)),
            new XElement("kg", CargoText.Number(request.Kg)),
            new XElement("description", CargoText.Cut(request.Description, 255)),
            new XElement("emailAddress", r.Email ?? ""),
            new XElement("taxNumber", r.TaxNumber ?? ""),
            new XElement("taxOfficeName", r.TaxOffice ?? ""),
            // xs:long fields the service requires even when unused.
            new XElement("taxOfficeId", 0),
            new XElement("ttInvoiceAmount", cod ? CargoText.Number(request.CashOnDelivery!.Value) : ""),
            new XElement("ttCollectionType", cod && request.CashOnDeliveryByCard ? 1 : 0),
            new XElement("ttDocumentId", 0),
            new XElement("ttDocumentSaveType", 0),
            new XElement("dcSelectedCredit", 0),
            new XElement("dcCreditRule", 0));

        var body = await Call(Operation("createShipment", "userLanguage", order), cancellationToken);
        string? flag = Soap.Child(body, "outFlag");
        var detail = Soap.Find(body, "shippingOrderDetailVO");
        string? code = Soap.Child(detail, "errCode");
        bool ok = flag == "0" && (code is null or "0");
        return new ShipmentResult(request.ReferenceKey, ok, Message: ok ? null : Soap.Child(detail, "errMessage") ?? Soap.Child(body, "outResult"),
            ErrorCode: ok ? null : code ?? flag);
    }

    public async Task<bool> CancelAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        var body = await Call(Operation("cancelShipment", "userLanguage", new XElement("cargoKeys", referenceKey)), cancellationToken);
        string? status = Soap.Child(body, "operationStatus");
        // 82520: already cancelled.
        return status is "CNL" or "ISC" || Soap.Child(body, "errCode") == "82520";
    }

    public async Task<TrackingInfo?> TrackAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        var body = await Call(Operation("queryShipment", "wsLanguage",
            new XElement("keys", referenceKey), new XElement("keyType", 0),
            new XElement("addHistoricalData", true), new XElement("onlyTracking", false)), cancellationToken);
        var detail = Soap.Find(body, "shippingDeliveryDetailVO");
        if (detail is null || Soap.Child(detail, "errCode") is "82519") return null;

        var item = Soap.Find(detail, "shippingDeliveryItemDetailVO");
        string? docId = Soap.Child(item, "docId");
        var events = Soap.All(item, "invDocCargoVOArray").Select(e => new TrackingEvent(
            Date(Soap.Child(e, "eventDate"), Soap.Child(e, "eventTime")),
            Soap.Child(e, "eventName") ?? "",
            string.Join(" / ", new[] { Soap.Child(e, "unitName"), Soap.Child(e, "townName"), Soap.Child(e, "cityName") }.Where(s => s is not null)))).ToList();
        string? statusCode = Soap.Child(detail, "operationStatus");
        var status = statusCode switch
        {
            "NOP" => ShipmentStatus.Created,
            "ISR" => ShipmentStatus.Accepted,
            "IND" => ShipmentStatus.InTransit,
            "DLV" => ShipmentStatus.Delivered,
            "CNL" or "ISC" or "BI" => ShipmentStatus.Cancelled,
            _ => ShipmentStatus.Unknown
        };
        // In transit is coarse: the last event tells delivery attempts and returns apart.
        if (status == ShipmentStatus.InTransit && events.Count > 0 && CargoText.FromText(events[^1].Text) is var last and not ShipmentStatus.Unknown)
            status = last;
        return new TrackingInfo(referenceKey, status, docId, Soap.Child(item, "trackingUrl") ?? (docId is null ? null : TrackingUrl(docId)),
            Soap.Child(detail, "operationMessage"), events);
    }

    private static DateTime? Date(string? date, string? time)
        => DateTime.TryParseExact($"{date}{(time ?? "000000").PadLeft(6, '0')}", "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public string TrackingUrl(string trackingNumber)
        => $"https://www.yurticikargo.com/tr/online-servisler/gonderi-sorgula?code={Uri.EscapeDataString(trackingNumber)}";
}

using System.Globalization;
using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Shipping;

/// <summary>Bound from "IronNet:Services:Shipping:Aras". Test user: neodyum / nd2580, customer code 1932448851342.</summary>
public sealed class ArasOptions : IValidatedOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>The query service's user; the shipment user when empty.</summary>
    public string? QueryUsername { get; set; }
    public string? QueryPassword { get; set; }
    /// <summary>Müşteri kodu, for the query service.</summary>
    public string CustomerCode { get; set; } = "";
    public bool UseTest { get; set; }
    public string? ShipmentUrl { get; set; }
    public string? QueryUrl { get; set; }

    internal string ShipmentEndpoint => ShipmentUrl ?? (UseTest
        ? "https://customerservicestest.araskargo.com.tr/arascargoservice/arascargoservice.asmx"
        : "https://customerws.araskargo.com.tr/arascargoservice.asmx");

    internal string QueryEndpoint => QueryUrl ?? (UseTest
        ? "https://customerservicestest.araskargo.com.tr/ArasCargoIntegrationService.svc"
        : "https://customerservices.araskargo.com.tr/ArasCargoCustomerIntegrationService/ArasCargoIntegrationService.svc");

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(Username, "Username").Required(Password, "Password").Required(CustomerCode, "CustomerCode");
}

/// <summary>
/// Aras Kargo: SetOrder and CancelDispatch on the shipment service, GetQueryJSON on the customer query service
/// (query type 1: by your IntegrationCode). The tracking number exists once the branch issues the waybill.
/// </summary>
public sealed class ArasCargoProvider(HttpClient http, IOptions<ArasOptions> options) : ICargoProvider
{
    private static readonly XNamespace Ns = "http://tempuri.org/";

    public string Name => "aras";

    private ArasOptions O => options.Value;

    public async Task<ShipmentResult> CreateAsync(ShipmentRequest request, CancellationToken cancellationToken = default)
    {
        var r = request.Receiver;
        bool cod = request.CashOnDelivery is > 0;
        XElement E(string name, object? value) => new(Ns + name, value ?? "");
        var order = new XElement(Ns + "Order",
            E("UserName", O.Username), E("Password", O.Password),
            E("TradingWaybillNumber", CargoText.Cut(request.InvoiceNumber ?? request.ReferenceKey, 16)),
            E("InvoiceNumber", request.InvoiceNumber),
            E("IntegrationCode", request.ReferenceKey),
            E("ReceiverName", CargoText.Cut(r.Name, 100)),
            E("ReceiverAddress", CargoText.Cut(r.Address, 250)),
            E("ReceiverPhone1", CargoText.Phone11(r.Phone)),
            E("ReceiverCityName", r.City),
            E("ReceiverTownName", r.District),
            E("VolumetricWeight", CargoText.Number(request.Desi)),
            E("Weight", CargoText.Number(request.Kg)),
            E("PieceCount", request.Pieces),
            E("Description", request.Description),
            E("TaxNumber", r.TaxNumber),
            E("TaxOffice", r.TaxOffice),
            E("PayorTypeCode", request.ReceiverPays ? 2 : 1),
            E("IsWorldWide", 0),
            E("IsCod", cod ? 1 : 0),
            E("CodAmount", cod ? CargoText.Number(request.CashOnDelivery!.Value) : "0"),
            E("CodCollectionType", cod && request.CashOnDeliveryByCard ? 1 : 0),
            E("CodBillingType", 0),
            new XElement(Ns + "PieceDetails", Enumerable.Range(1, Math.Max(1, request.Pieces)).Select(i => new XElement(Ns + "PieceDetail",
                E("BarcodeNumber", $"{request.ReferenceKey}{i:00}"),
                E("VolumetricWeight", CargoText.Number(request.Desi / Math.Max(1, request.Pieces))),
                E("Weight", CargoText.Number(request.Kg / Math.Max(1, request.Pieces)))))));
        var operation = new XElement(Ns + "SetOrder", new XElement(Ns + "orderInfo", order), E("userName", O.Username), E("password", O.Password));

        var body = await Soap.CallAsync(http, O.ShipmentEndpoint, "http://tempuri.org/SetOrder", operation, cancellationToken);
        string? code = Soap.Child(body, "ResultCode");
        bool ok = code == "0";
        return new ShipmentResult(request.ReferenceKey, ok, Message: ok ? null : Soap.Child(body, "ResultMessage"), ErrorCode: ok ? null : code);
    }

    public async Task<bool> CancelAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        var operation = new XElement(Ns + "CancelDispatch", new XElement(Ns + "userName", O.Username), new XElement(Ns + "password", O.Password),
            new XElement(Ns + "integrationCode", referenceKey));
        var body = await Soap.CallAsync(http, O.ShipmentEndpoint, "http://tempuri.org/CancelDispatch", operation, cancellationToken);
        // 0: cancelled, 1: deleted; 999: the waybill is issued, too late.
        return Soap.Child(body, "ResultCode") is "0" or "1";
    }

    public async Task<TrackingInfo?> TrackAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        string E(string? s) => SecurityElement.Escape(s ?? "");
        // The query service takes its arguments as XML text inside the SOAP strings.
        string login = $"<LoginInfo><UserName>{E(O.QueryUsername ?? O.Username)}</UserName><Password>{E(O.QueryPassword ?? O.Password)}</Password><CustomerCode>{E(O.CustomerCode)}</CustomerCode></LoginInfo>";
        string query = $"<QueryInfo><QueryType>1</QueryType><IntegrationCode>{E(referenceKey)}</IntegrationCode></QueryInfo>";
        var operation = new XElement(Ns + "GetQueryJSON", new XElement(Ns + "loginInfo", login), new XElement(Ns + "queryInfo", query));
        var body = await Soap.CallAsync(http, O.QueryEndpoint, "http://tempuri.org/IArasCargoIntegrationService/GetQueryJSON", operation, cancellationToken);

        JsonNode? cargo;
        try
        {
            cargo = JsonNode.Parse(Soap.Child(body, "GetQueryJSONResult") ?? "{}")?["QueryResult"]?["Cargo"];
        }
        catch (JsonException)
        {
            throw new CargoProviderException("Aras answered the query with something that is not JSON.");
        }
        if (cargo is JsonArray { Count: > 0 } list) cargo = list[0];
        if (cargo is not JsonObject row) return null;

        string? Text(string key) => row[key] is JsonValue v ? v.ToString() is { Length: > 0 } s ? s : null : null;
        string? number = Text("KARGO_TAKIP_NO");
        var status = Text("DURUM_KODU") switch
        {
            "1" => ShipmentStatus.Accepted,
            "2" => ShipmentStatus.InTransit,
            "3" => ShipmentStatus.AtDeliveryBranch,
            "4" => ShipmentStatus.OutForDelivery,
            "5" or "6" => ShipmentStatus.Delivered,
            "7" => ShipmentStatus.InTransit,
            _ => CargoText.FromText(Text("DURUMU"))
        };
        return new TrackingInfo(referenceKey, status, number, number is null ? null : TrackingUrl(number), Text("DURUMU"), []);
    }

    public string TrackingUrl(string trackingNumber)
        => $"https://kargotakip.araskargo.com.tr/mainpage.aspx?code={Uri.EscapeDataString(trackingNumber)}";
}

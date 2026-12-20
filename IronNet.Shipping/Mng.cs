using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Shipping;

/// <summary>
/// Bound from "IronNet:Services:Shipping:Mng". ClientId / ClientSecret come from the app created on
/// apizone.mngkargo.com.tr (subscribed to Identity, Standard Command, Standard Query, Barcode Command and CBS Info);
/// CustomerNumber / Password are the MNG customer account.
/// </summary>
public sealed class MngOptions : IValidatedOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string CustomerNumber { get; set; } = "";
    public string Password { get; set; } = "";
    public bool UseTest { get; set; }
    public string? BaseUrl { get; set; }

    internal string Base => (BaseUrl ?? (UseTest ? "https://testapi.mngkargo.com.tr/mngapi/api" : "https://api.mngkargo.com.tr/mngapi/api")).TrimEnd('/');

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(ClientId, "ClientId").Required(ClientSecret, "ClientSecret")
        .Required(CustomerNumber, "CustomerNumber").Required(Password, "Password");
}

/// <summary>
/// MNG Kargo (DHL eCommerce Türkiye) REST API: a JWT from /token, then createOrder + createbarcode, cancel, and
/// getshipmentstatus / trackshipment by your referenceId (stored upper case).
/// </summary>
public sealed class MngCargoProvider(HttpClient http, IOptions<MngOptions> options, TimeProvider? time = null) : ICargoProvider
{
    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static (string Key, string Token, DateTimeOffset Expires)? _token;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string Name => "mng";

    private MngOptions O => options.Value;

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        string key = $"{O.Base}|{O.CustomerNumber}";
        if (_token is { } t && t.Key == key && t.Expires > _time.GetUtcNow()) return t.Token;
        await TokenLock.WaitAsync(ct);
        try
        {
            if (_token is { } again && again.Key == key && again.Expires > _time.GetUtcNow()) return again.Token;
            var answer = await SendAsync(HttpMethod.Post, "/token", new JsonObject
            {
                ["customerNumber"] = O.CustomerNumber, ["password"] = O.Password, ["identityType"] = 1
            }, token: null, ct);
            string jwt = Text(answer, "jwt") ?? throw new CargoProviderException("MNG returned no token.");
            // Tokens live about 8 hours; take a new one well before.
            _token = (key, jwt, _time.GetUtcNow().AddHours(6));
            return jwt;
        }
        finally
        {
            TokenLock.Release();
        }
    }

    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonNode? body, string? token, CancellationToken ct, bool notFoundIsNull = false, bool unwrap = true)
    {
        using var request = new HttpRequestMessage(method, O.Base + path) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("X-IBM-Client-Id", O.ClientId);
        request.Headers.TryAddWithoutValidation("X-IBM-Client-Secret", O.ClientSecret);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response;
        string text;
        try
        {
            response = await http.SendAsync(request, ct);
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new CargoProviderException($"MNG could not be reached ({e.Message}).");
        }
        using (response)
        {
            if (notFoundIsNull && response.StatusCode == HttpStatusCode.NotFound) return null;
            JsonNode? json = null;
            try
            {
                json = text.Length == 0 ? null : JsonNode.Parse(text);
            }
            catch (JsonException)
            {
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized && token is not null) _token = null;
            // Success answers are often arrays; only an object can carry the error envelope.
            var error = json is JsonObject envelope ? envelope["error"] as JsonObject : null;
            if (!response.IsSuccessStatusCode || error is not null)
            {
                throw new CargoProviderException(Text(error, "description") ?? Text(error, "message") ?? $"MNG answered {(int)response.StatusCode}.", Text(error, "code"));
            }
            // Many answers are a one-element array.
            return unwrap && json is JsonArray { Count: > 0 } list ? list[0] : json;
        }
    }

    private static string? Text(JsonNode? node, string key) => node is JsonObject o && o[key] is JsonValue v ? v.ToString() is { Length: > 0 } s ? s : null : null;

    public async Task<ShipmentResult> CreateAsync(ShipmentRequest request, CancellationToken cancellationToken = default)
    {
        string token = await TokenAsync(cancellationToken);
        var r = request.Receiver;
        string reference = request.ReferenceKey.ToUpperInvariant();
        bool cod = request.CashOnDelivery is > 0;
        var order = new JsonObject
        {
            ["order"] = new JsonObject
            {
                ["referenceId"] = reference,
                ["barcode"] = reference,
                ["billOfLandingId"] = request.InvoiceNumber ?? reference,
                ["isCOD"] = cod ? 1 : 0,
                ["codAmount"] = cod ? request.CashOnDelivery : 0,
                ["shipmentServiceType"] = 1,
                ["packagingType"] = 3,
                ["content"] = CargoText.Cut(request.Description ?? "", 100),
                ["smsPreference1"] = 1,
                ["smsPreference2"] = 0,
                ["smsPreference3"] = 0,
                ["paymentType"] = request.ReceiverPays ? 2 : 1,
                ["deliveryType"] = 1,
                ["description"] = request.Description ?? ""
            },
            ["orderPieceList"] = new JsonArray(Enumerable.Range(1, Math.Max(1, request.Pieces)).Select(i => (JsonNode)new JsonObject
            {
                ["barcode"] = $"{reference}_{i}",
                ["desi"] = request.Desi / Math.Max(1, request.Pieces),
                ["kg"] = request.Kg / Math.Max(1, request.Pieces),
                ["content"] = CargoText.Cut(request.Description ?? "", 100)
            }).ToArray()),
            ["recipient"] = new JsonObject
            {
                ["cityName"] = r.City,
                ["districtName"] = r.District,
                ["address"] = r.Address,
                ["email"] = r.Email ?? "",
                ["fullName"] = r.Name,
                ["mobilePhoneNumber"] = CargoText.Phone10(r.Phone),
                ["taxOffice"] = r.TaxOffice ?? "",
                ["taxNumber"] = r.TaxNumber ?? ""
            }
        };
        try
        {
            await SendAsync(HttpMethod.Post, "/standardcmdapi/createOrder", order, token, cancellationToken);
            var barcode = await SendAsync(HttpMethod.Post, "/barcodecmdapi/createbarcode", new JsonObject
            {
                ["referenceId"] = reference, ["billOfLandingId"] = request.InvoiceNumber ?? reference,
                ["isCOD"] = cod ? 1 : 0, ["codAmount"] = cod ? request.CashOnDelivery : 0, ["packagingType"] = 3
            }, token, cancellationToken);
            string? shipmentId = Text(barcode, "shipmentId");
            string? label = barcode?["barcodes"] is JsonArray { Count: > 0 } codes ? Text(codes[0], "value") : null;
            return new ShipmentResult(request.ReferenceKey, true, shipmentId, Label: label);
        }
        catch (CargoProviderException e) when (e.Code is not null)
        {
            return new ShipmentResult(request.ReferenceKey, false, Message: e.Message, ErrorCode: e.Code);
        }
    }

    public async Task<bool> CancelAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        string token = await TokenAsync(cancellationToken);
        try
        {
            await SendAsync(HttpMethod.Put, $"/standardcmdapi/cancelorder/{Uri.EscapeDataString(referenceKey.ToUpperInvariant())}", null, token, cancellationToken);
            return true;
        }
        catch (CargoProviderException e) when (e.Code is not null)
        {
            return false;
        }
    }

    public async Task<TrackingInfo?> TrackAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        string token = await TokenAsync(cancellationToken);
        string reference = Uri.EscapeDataString(referenceKey.ToUpperInvariant());
        var status = await SendAsync(HttpMethod.Get, $"/standardqueryapi/getshipmentstatus/{reference}", null, token, cancellationToken, notFoundIsNull: true);
        if (status is null) return null;
        var events = await SendAsync(HttpMethod.Get, $"/standardqueryapi/trackshipment/{reference}", null, token, cancellationToken,
            notFoundIsNull: true, unwrap: false);

        var list = new List<TrackingEvent>();
        foreach (var e in events as JsonArray ?? [])
            list.Add(new TrackingEvent(DateTime.TryParse(Text(e, "eventDateTime2") ?? Text(e, "eventDateTime"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var at) ? at : null, Text(e, "eventStatus") ?? "", Text(e, "location")));

        string? number = Text(status, "shipmentId");
        var code = Text(status, "shipmentStatusCode") switch
        {
            "1" => ShipmentStatus.Created,
            "2" => ShipmentStatus.InTransit,
            "3" => ShipmentStatus.AtDeliveryBranch,
            "4" => ShipmentStatus.OutForDelivery,
            "5" => ShipmentStatus.Delivered,
            "6" => ShipmentStatus.NotDelivered,
            "7" => ShipmentStatus.Returning,
            "8" => ShipmentStatus.Problem,
            _ => ShipmentStatus.Unknown
        };
        return new TrackingInfo(referenceKey, code, number, Text(status, "trackingUrl") ?? (number is null ? null : TrackingUrl(number)),
            Text(status, "shipmentStatus"), list);
    }

    public string TrackingUrl(string trackingNumber) => $"https://kargotakip.mngkargo.com.tr/?takipNo={Uri.EscapeDataString(trackingNumber)}";

    internal static void ResetToken() => _token = null;
}

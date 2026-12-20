using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;

namespace IronNet.Shipping;

/// <summary>Where a shipment is, the same for every carrier.</summary>
public enum ShipmentStatus
{
    /// <summary>Known to the carrier, not yet handed over.</summary>
    Created,
    /// <summary>Taken in by the origin branch.</summary>
    Accepted,
    InTransit,
    AtDeliveryBranch,
    OutForDelivery,
    Delivered,
    /// <summary>A delivery attempt failed (nobody home, wrong address).</summary>
    NotDelivered,
    Returning,
    Returned,
    Cancelled,
    /// <summary>The carrier needs something from the sender.</summary>
    Problem,
    Unknown
}

public sealed class ShipmentReceiver
{
    public required string Name { get; init; }
    public required string Address { get; init; }
    /// <summary>İl.</summary>
    public required string City { get; init; }
    /// <summary>İlçe.</summary>
    public required string District { get; init; }
    /// <summary>Mobile phone; written in the form each carrier expects (digits only, 10 or 11 digits).</summary>
    public required string Phone { get; init; }
    public string? Email { get; init; }
    /// <summary>TCKN or VKN; MNG requires one.</summary>
    public string? TaxNumber { get; init; }
    public string? TaxOffice { get; init; }
}

public sealed class ShipmentRequest
{
    /// <summary>
    /// Your unique key for the shipment (order number): every later call uses it. Letters and digits, at most
    /// 20 characters (Yurtiçi cargoKey, Aras IntegrationCode, MNG referenceId, Sürat OzelKargoTakipNo).
    /// </summary>
    public required string ReferenceKey { get; init; }
    public required ShipmentReceiver Receiver { get; init; }
    /// <summary>Invoice or waybill number printed on the label.</summary>
    public string? InvoiceNumber { get; init; }
    public int Pieces { get; init; } = 1;
    public decimal Desi { get; init; } = 1;
    public decimal Kg { get; init; } = 1;
    public string? Description { get; init; }
    /// <summary>Kapıda ödeme: the amount to collect (TRY); null for none.</summary>
    public decimal? CashOnDelivery { get; init; }
    /// <summary>Collect cash on delivery by card instead of cash.</summary>
    public bool CashOnDeliveryByCard { get; init; }
    /// <summary>The receiver pays the shipping (alıcı ödemeli).</summary>
    public bool ReceiverPays { get; init; }
}

public sealed record ShipmentResult(string ReferenceKey, bool Succeeded, string? TrackingNumber = null, string? Message = null,
    string? Label = null, string? ErrorCode = null);

public sealed record TrackingEvent(DateTime? At, string Text, string? Location);

public sealed record TrackingInfo(
    string ReferenceKey,
    ShipmentStatus Status,
    string? TrackingNumber,
    string? TrackingUrl,
    string? StatusText,
    IReadOnlyList<TrackingEvent> Events);

/// <summary>
/// A cargo carrier. The shipment is identified by your <see cref="ShipmentRequest.ReferenceKey"/>; the carrier's
/// tracking number exists only after the branch takes the parcel in, so read it from <see cref="TrackAsync"/>.
/// </summary>
public interface ICargoProvider
{
    /// <summary>"yurtici", "aras", "mng", "surat".</summary>
    string Name { get; }

    Task<ShipmentResult> CreateAsync(ShipmentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Cancels a shipment not yet taken in; false when the carrier refuses (already on its way).</summary>
    Task<bool> CancelAsync(string referenceKey, CancellationToken cancellationToken = default);

    /// <summary>The shipment's state; null when the carrier does not know the key.</summary>
    Task<TrackingInfo?> TrackAsync(string referenceKey, CancellationToken cancellationToken = default);

    /// <summary>The carrier's public tracking page for the customer.</summary>
    string? TrackingUrl(string trackingNumber);
}

/// <summary>The carriers registered with AddIronNetShipping, by name.</summary>
public interface ICargoProviders
{
    IReadOnlyCollection<string> Names { get; }
    ICargoProvider Get(string name);
}

/// <summary>The carrier could not be reached or answered with an error that is not about the shipment.</summary>
public sealed class CargoProviderException(string message, string? code = null) : Exception(message)
{
    public string? Code { get; } = code;
}

/// <summary>A stand-in that keeps shipments in memory; move them along with <see cref="SetStatus"/>.</summary>
public sealed class InMemoryCargoProvider : ICargoProvider
{
    private readonly ConcurrentDictionary<string, (ShipmentRequest Request, TrackingInfo Info)> _shipments = new();

    public string Name => "memory";

    public IReadOnlyList<ShipmentRequest> Shipments => _shipments.Values.Select(s => s.Request).ToList();

    public Task<ShipmentResult> CreateAsync(ShipmentRequest request, CancellationToken cancellationToken = default)
    {
        var info = new TrackingInfo(request.ReferenceKey, ShipmentStatus.Created, null, null, null, []);
        return Task.FromResult(_shipments.TryAdd(request.ReferenceKey, (request, info))
            ? new ShipmentResult(request.ReferenceKey, true)
            : new ShipmentResult(request.ReferenceKey, false, Message: "The reference key is already used.", ErrorCode: "duplicate"));
    }

    public Task<bool> CancelAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        if (!_shipments.TryGetValue(referenceKey, out var s) || s.Info.Status is not (ShipmentStatus.Created or ShipmentStatus.Cancelled))
            return Task.FromResult(false);
        _shipments[referenceKey] = (s.Request, s.Info with { Status = ShipmentStatus.Cancelled });
        return Task.FromResult(true);
    }

    public Task<TrackingInfo?> TrackAsync(string referenceKey, CancellationToken cancellationToken = default)
        => Task.FromResult(_shipments.TryGetValue(referenceKey, out var s) ? s.Info : null);

    public InMemoryCargoProvider SetStatus(string referenceKey, ShipmentStatus status, string? trackingNumber = null)
    {
        var (request, info) = _shipments[referenceKey];
        _shipments[referenceKey] = (request, info with
        {
            Status = status,
            TrackingNumber = trackingNumber ?? info.TrackingNumber,
            Events = [.. info.Events, new TrackingEvent(DateTime.UtcNow, status.ToString(), null)]
        });
        return this;
    }

    public string? TrackingUrl(string trackingNumber) => null;
}

/// <summary>SOAP 1.1 calls without generated proxies.</summary>
internal static class Soap
{
    public static readonly XNamespace Envelope = "http://schemas.xmlsoap.org/soap/envelope/";

    public static async Task<XElement> CallAsync(HttpClient http, string url, string action, XElement operation, CancellationToken ct)
    {
        var document = new XDocument(new XElement(Envelope + "Envelope", new XAttribute(XNamespace.Xmlns + "soap", Envelope),
            new XElement(Envelope + "Body", operation)));
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(document.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{action}\"");

        string text;
        try
        {
            using var response = await http.SendAsync(request, ct);
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new CargoProviderException($"The carrier could not be reached ({e.Message}).");
        }

        XDocument answer;
        try
        {
            answer = XDocument.Parse(text);
        }
        catch (System.Xml.XmlException)
        {
            throw new CargoProviderException("The carrier answered with something that is not SOAP.");
        }
        var body = answer.Root?.Element(Envelope + "Body") ?? throw new CargoProviderException("The carrier's answer has no SOAP body.");
        if (body.Element(Envelope + "Fault") is { } fault)
            throw new CargoProviderException(Child(fault, "faultstring") ?? "SOAP fault", Child(fault, "faultcode"));
        return body;
    }

    /// <summary>The first descendant with this local name, whatever its namespace (carriers mix qualified and unqualified elements).</summary>
    public static XElement? Find(XContainer? node, string name) => node?.Descendants().FirstOrDefault(e => e.Name.LocalName == name);

    public static IEnumerable<XElement> All(XContainer? node, string name) => node?.Descendants().Where(e => e.Name.LocalName == name) ?? [];

    public static string? Child(XContainer? node, string name) => Find(node, name)?.Value is { Length: > 0 } v ? v.Trim() : null;
}

internal static class CargoText
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static string Digits(string? phone) => new((phone ?? "").Where(char.IsAsciiDigit).ToArray());

    /// <summary>10 digits without the leading 0 or 90 (5xx…).</summary>
    public static string Phone10(string? phone)
    {
        string d = Digits(phone);
        if (d.StartsWith("90") && d.Length == 12) d = d[2..];
        return d.StartsWith('0') ? d[1..] : d;
    }

    /// <summary>11 digits with the leading 0 (05xx…).</summary>
    public static string Phone11(string? phone) => "0" + Phone10(phone);

    public static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string Upper(string value) => value.ToUpper(Tr);

    public static string Cut(string? value, int max) => value is null ? "" : value.Length <= max ? value : value[..max];

    /// <summary>A status from the carrier's Turkish text, for carriers that give no codes.</summary>
    public static ShipmentStatus FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ShipmentStatus.Unknown;
        string t = Upper(text);
        if (t.Contains("İPTAL")) return ShipmentStatus.Cancelled;
        if (t.Contains("İADE")) return t.Contains("EDİLDİ") ? ShipmentStatus.Returned : ShipmentStatus.Returning;
        if (t.Contains("TESLİM EDİLEMEDİ") || t.Contains("TESLİM EDİLEMEMİŞ")) return ShipmentStatus.NotDelivered;
        if (t.Contains("TESLİM EDİLDİ") || t.Contains("TESLİM ALINDI") && t.Contains("ALICI")) return ShipmentStatus.Delivered;
        if (t.Contains("DAĞITIM") || t.Contains("DAGITIM")) return ShipmentStatus.OutForDelivery;
        if (t.Contains("TRANSFER") || t.Contains("YOLDA") || t.Contains("SEVK")) return ShipmentStatus.InTransit;
        if (t.Contains("ŞUBE") || t.Contains("KABUL")) return ShipmentStatus.Accepted;
        return ShipmentStatus.Unknown;
    }
}

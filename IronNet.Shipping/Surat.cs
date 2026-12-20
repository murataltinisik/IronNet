using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.Shipping;

/// <summary>
/// Bound from "IronNet:Services:Shipping:Surat". <see cref="CustomerCode"/> is the 10-digit cari kodu;
/// <see cref="Password"/> creates and cancels, <see cref="WebPassword"/> (set at ekargo.suratkargo.com.tr) tracks.
/// </summary>
public sealed class SuratOptions : IValidatedOptions
{
    public string CustomerCode { get; set; } = "";
    public string Password { get; set; } = "";
    public string WebPassword { get; set; } = "";
    public bool UseTest { get; set; }
    public string? Url { get; set; }

    internal string Endpoint => Url ?? (UseTest ? "https://prova.suratkargo.com.tr/services.asmx" : "https://webservices.suratkargo.com.tr/services.asmx");

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(CustomerCode, "CustomerCode").Required(Password, "Password").Required(WebPassword, "WebPassword");
}

/// <summary>
/// Sürat Kargo web services: GonderiyiKargoyaGonderYeniSiparisBarkodOlustur, GonderiSil and WebSiparisKodu
/// by your OzelKargoTakipNo. Sürat gives status texts, not codes; they are mapped by their words.
/// </summary>
public sealed class SuratCargoProvider(HttpClient http, IOptions<SuratOptions> options) : ICargoProvider
{
    private static readonly XNamespace Ns = "http://tempuri.org/";

    public string Name => "surat";

    private SuratOptions O => options.Value;

    public async Task<ShipmentResult> CreateAsync(ShipmentRequest request, CancellationToken cancellationToken = default)
    {
        var r = request.Receiver;
        bool cod = request.CashOnDelivery is > 0;
        XElement E(string name, object? value) => new(Ns + name, value ?? "");
        var shipment = new XElement(Ns + "Gonderi",
            E("KisiKurum", CargoText.Cut(r.Name, 100)),
            E("SahisBirim", ""),
            E("AliciAdresi", r.Address),
            E("Il", r.City),
            E("Ilce", r.District),
            E("TelefonEv", ""),
            E("TelefonIs", ""),
            E("TelefonCep", CargoText.Phone11(r.Phone)),
            E("Email", r.Email),
            E("AliciKodu", ""),
            E("KargoTuru", 3),
            E("OdemeTipi", request.ReceiverPays ? 2 : 1),
            E("IrsaliyeSeriNo", ""),
            E("IrsaliyeSiraNo", request.InvoiceNumber),
            E("ReferansNo", request.ReferenceKey),
            E("OzelKargoTakipNo", request.ReferenceKey),
            E("Adet", request.Pieces),
            E("BirimDesi", CargoText.Number(request.Desi)),
            E("BirimKg", CargoText.Number(request.Kg)),
            E("KargoIcerigi", request.Description),
            E("KapidanOdemeTahsilatTipi", cod ? request.CashOnDeliveryByCard ? 2 : 1 : 0),
            E("KapidanOdemeTutari", cod ? CargoText.Number(request.CashOnDelivery!.Value) : "0"),
            E("EkHizmetler", ""),
            E("SevkAdresi", ""),
            E("TeslimSekli", 1),
            E("TasimaSekli", 0),
            E("GonderiSekli", 0),
            E("TeslimSubeKodu", ""),
            E("Pazaryerimi", 0),
            E("EntegrasyonFirmasi", ""),
            E("Iademi", false));
        var body = await Soap.CallAsync(http, O.Endpoint, "http://tempuri.org/GonderiyiKargoyaGonderYeniSiparisBarkodOlustur",
            new XElement(Ns + "GonderiyiKargoyaGonderYeniSiparisBarkodOlustur", E("KullaniciAdi", O.CustomerCode), E("Sifre", O.Password), shipment), cancellationToken);
        bool error = string.Equals(Soap.Child(body, "isError"), "true", StringComparison.OrdinalIgnoreCase);
        string? message = Soap.Child(body, "Message");
        string? barcode = Soap.Child(body, "Barcode");
        // On an error Message may be just a code, with the text in Barcode.
        return error
            ? new ShipmentResult(request.ReferenceKey, false, Message: barcode ?? message, ErrorCode: message)
            : new ShipmentResult(request.ReferenceKey, true, Label: barcode);
    }

    public async Task<bool> CancelAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        var body = await Soap.CallAsync(http, O.Endpoint, "http://tempuri.org/GonderiSil", new XElement(Ns + "GonderiSil",
            new XElement(Ns + "cariKodu", O.CustomerCode), new XElement(Ns + "WebPassword", O.WebPassword),
            new XElement(Ns + "ozelKargoTakipNo", referenceKey)), cancellationToken);
        string? result = Soap.Child(body, "GonderiSilResult");
        return result is not null && (result.Equals("true", StringComparison.OrdinalIgnoreCase) || CargoText.Upper(result).Contains("SİLİNDİ") || CargoText.Upper(result).Contains("BAŞARI"));
    }

    public async Task<TrackingInfo?> TrackAsync(string referenceKey, CancellationToken cancellationToken = default)
    {
        var body = await Soap.CallAsync(http, O.Endpoint, "http://tempuri.org/WebSiparisKodu", new XElement(Ns + "WebSiparisKodu",
            new XElement(Ns + "GonderenCariKodu", O.CustomerCode), new XElement(Ns + "Sifre", O.WebPassword),
            new XElement(Ns + "WebSiparisKodu", referenceKey)), cancellationToken);
        // A .NET DataSet: the row is a <Table> inside the diffgram.
        var row = Soap.Find(body, "Table");
        if (row is null) return null;
        string? number = Soap.Child(row, "TakipNo");
        string? text = Soap.Child(row, "Durum") ?? Soap.Child(row, "TeslimatDurum");
        var status = CargoText.FromText(text);
        if (status == ShipmentStatus.Unknown && !string.IsNullOrEmpty(Soap.Child(row, "TeslimAlan"))) status = ShipmentStatus.Delivered;
        if (status == ShipmentStatus.Unknown && number is null) status = ShipmentStatus.Created;
        return new TrackingInfo(referenceKey, status, number, number is null ? null : TrackingUrl(number), text, []);
    }

    public string TrackingUrl(string trackingNumber) => $"https://www.suratkargo.com.tr/KargoTakip/?kargotakipno={Uri.EscapeDataString(trackingNumber)}";
}

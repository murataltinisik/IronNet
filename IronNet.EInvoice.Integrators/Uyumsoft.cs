using System.Globalization;
using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.EInvoice.Integrators;

/// <summary>Bound from "IronNet:Services:EInvoice:Uyumsoft": the integration (web service) user.</summary>
public sealed class UyumsoftOptions : IValidatedOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public bool UseTest { get; set; }
    public string? Url { get; set; }

    internal string Endpoint => Url ?? (UseTest ? "https://efatura-test.uyumsoft.com.tr/Services/Integration" : "https://efatura.uyumsoft.com.tr/Services/Integration");

    public IEnumerable<string> Validate() => new OptionErrors().Required(Username, "Username").Required(Password, "Password");
}

/// <summary>
/// Uyumsoft's WCF Integration service: WS-Security UsernameToken on every call, the UBL invoice inline in SendInvoice
/// (Scenario eInvoice or eArchive), GetUserAliasses for e-Fatura users and QueryOutboxInvoiceStatus for states.
/// </summary>
public sealed class UyumsoftEInvoiceProvider(HttpClient http, IOptions<UyumsoftOptions> options, TimeProvider? clock = null) : IEInvoiceProvider
{
    private static readonly XNamespace Tem = "http://tempuri.org/";
    private static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    private UyumsoftOptions O => options.Value;

    private XElement Security()
    {
        // WCF with TransportWithMessageCredential wants a timestamp next to the token.
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        return new XElement(Wsse + "Security", new XAttribute(Soap.Envelope + "mustUnderstand", "1"),
            new XAttribute(XNamespace.Xmlns + "wsse", Wsse), new XAttribute(XNamespace.Xmlns + "wsu", Wsu),
            new XElement(Wsu + "Timestamp",
                new XElement(Wsu + "Created", now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)),
                new XElement(Wsu + "Expires", now.AddMinutes(5).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture))),
            new XElement(Wsse + "UsernameToken",
                new XElement(Wsse + "Username", O.Username),
                new XElement(Wsse + "Password",
                    new XAttribute("Type", "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordText"), O.Password)));
    }

    private async Task<XElement> CallAsync(string operation, XElement request, string resultName, CancellationToken ct)
    {
        var body = await Soap.CallAsync(http, O.Endpoint, "http://tempuri.org/IIntegration/" + operation, request, ct, Security());
        var result = Soap.Find(body, resultName) ?? throw new IntegratorException($"Uyumsoft's {operation} answer has no {resultName}.");
        if (!string.Equals(Soap.Attr(result, "IsSucceded"), "true", StringComparison.OrdinalIgnoreCase))
            throw new IntegratorException(Soap.Attr(result, "Message") ?? $"Uyumsoft refused {operation}.", "IsSucceded=false");
        return result;
    }

    public async Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)
    {
        var result = await CallAsync("GetUserAliasses", new XElement(Tem + "GetUserAliasses", new XElement(Tem + "vknTckn", taxNumber)),
            "GetUserAliassesResult", cancellationToken);
        var value = result.Element(Tem + "Value");
        var aliases = value?.Elements(Tem + "ReceiverboxAliases")
            .Where(a => !string.Equals(Soap.Attr(a, "Enabled"), "false", StringComparison.OrdinalIgnoreCase))
            .Select(a => Soap.Attr(a, "Alias")).OfType<string>().Distinct().ToList() ?? [];
        if (aliases.Count == 0) return null;
        return new EInvoiceRecipient(taxNumber, Soap.Attr(value!.Element(Tem + "Definition"), "Title") ?? "", aliases);
    }

    public async Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default)
    {
        var invoice = document.Invoice;
        bool archive = invoice.Profile == InvoiceProfile.Archive;

        // InvoiceInfo.Invoice is the UBL InvoiceType inline: the same children under a tempuri "Invoice" element.
        var ubl = XElement.Parse(System.Text.Encoding.UTF8.GetString(document.Xml).TrimStart('\uFEFF'));
        ubl.Attributes().Where(a => a.IsNamespaceDeclaration && a.Name == "xmlns").Remove();
        ubl.Name = Tem + "Invoice";

        var info = new XElement(Tem + "InvoiceInfo",
            new XAttribute("LocalDocumentId", invoice.Number),
            ubl,
            new XElement(Tem + "TargetCustomer",
                new XAttribute("VknTckn", invoice.Buyer.TaxNumber),
                document.RecipientAlias is { } alias ? new XAttribute("Alias", alias) : null,
                new XAttribute("Title", Title(invoice.Buyer))),
            archive ? new XElement(Tem + "EArchiveInvoiceInfo", new XAttribute("DeliveryType", invoice.SentElectronically ? "Electronic" : "Paper")) : null,
            new XElement(Tem + "Scenario", archive ? "eArchive" : "eInvoice"),
            new XElement(Tem + "CreateDateUtc", (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)));

        try
        {
            var result = await CallAsync("SendInvoice", new XElement(Tem + "SendInvoice", new XElement(Tem + "invoices", info)),
                "SendInvoiceResult", cancellationToken);
            string number = Soap.Attr(result.Element(Tem + "Value"), "Number") ?? invoice.Number;
            return new EInvoiceSubmission(invoice.Uuid, number, EInvoiceStatus.Queued, Soap.Attr(result, "Message"));
        }
        catch (IntegratorException e) when (e.Code == "IsSucceded=false")
        {
            return new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Failed, e.Message);
        }
    }

    public async Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)
    {
        var result = await CallAsync("QueryOutboxInvoiceStatus", new XElement(Tem + "QueryOutboxInvoiceStatus",
            new XElement(Tem + "invoiceIds", new XElement(Tem + "string", uuid.ToString()))), "QueryOutboxInvoiceStatusResult", cancellationToken);
        var value = result.Elements(Tem + "Value").FirstOrDefault();
        if (value is null) return null;
        var status = Soap.Attr(value, "Status") switch
        {
            "SentToGib" => EInvoiceStatus.Sent,
            "Approved" or "WaitingForAprovement" => EInvoiceStatus.Delivered,
            "Declined" or "Return" => EInvoiceStatus.Rejected,
            "Canceled" or "EArchivedCanceled" => EInvoiceStatus.Cancelled,
            "Error" => EInvoiceStatus.Failed,
            _ => EInvoiceStatus.Queued
        };
        return new EInvoiceSubmission(uuid, "", status, Soap.Attr(value, "Message"));
    }

    private static string Title(InvoiceParty party) => party.Name ?? $"{party.FirstName} {party.LastName}".Trim();
}

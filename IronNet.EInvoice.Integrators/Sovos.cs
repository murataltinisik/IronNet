using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.EInvoice.Integrators;

/// <summary>Bound from "IronNet:Services:EInvoice:Sovos": the Sovos (Foriba, fitbulut) web service user and your company.</summary>
public sealed class SovosOptions : IValidatedOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>Your VKN/TCKN: Sovos asks for it on every e-Fatura call.</summary>
    public string TaxNumber { get; set; } = "";
    /// <summary>Your sender box ("urn:mail:defaultgb@…").</summary>
    public string SenderAlias { get; set; } = "";
    /// <summary>e-Arşiv branch (şube); Sovos uses "default" when empty.</summary>
    public string? Branch { get; set; }
    public bool UseTest { get; set; }
    public string? InvoiceUrl { get; set; }
    public string? ArchiveUrl { get; set; }

    internal string Invoices => InvoiceUrl ?? (UseTest
        ? "https://efaturawstest.fitbulut.com/ClientEInvoiceServices/ClientEInvoiceServicesPort.svc"
        : "https://efaturaws.fitbulut.com/ClientEInvoiceServices/ClientEInvoiceServicesPort.svc");
    internal string Archive => ArchiveUrl ?? (UseTest
        ? "https://earsivwstest.fitbulut.com/ClientEArsivServicesPort.svc"
        : "https://earsivws.fitbulut.com/ClientEArsivServicesPort.svc");

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(Username, "Username").Required(Password, "Password").Required(TaxNumber, "TaxNumber").Required(SenderAlias, "SenderAlias");
}

/// <summary>
/// Sovos (Foriba) with HTTP Basic authentication: e-Fatura through ClientEInvoiceServices (getUserList, sendUBL with the zipped UBL,
/// getInvoiceStatus), e-Arşiv through ClientEArsivServices (sendInvoice, getStatus).
/// </summary>
public sealed class SovosEInvoiceProvider(HttpClient http, IOptions<SovosOptions> options) : IEInvoiceProvider
{
    // The single slash is how Sovos spells its namespace.
    private static readonly XNamespace Ein = "http:/fitcons.com/eInvoice/";
    private static readonly XNamespace Arc = "http://fitcons.com/earchive/invoice";

    private SovosOptions O => options.Value;

    private Task<XElement> Call(string url, string action, XElement request, CancellationToken ct)
        => Soap.CallAsync(http, url, action, request, ct, basicAuth: Packaging.Basic(O.Username, O.Password));

    public async Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)
    {
        var body = await Call(O.Invoices, "getUserList", new XElement(Ein + "getUserListRequest",
            new XElement(Ein + "Identifier", O.SenderAlias), new XElement(Ein + "VKN_TCKN", O.TaxNumber),
            new XElement(Ein + "Role", "PK"), new XElement(Ein + "Filter_VKN_TCKN", taxNumber)), cancellationToken);
        var users = Soap.All(body, "User").Where(u => Soap.Child(u, "Identifier") == taxNumber).ToList();
        var aliases = users.Select(u => Soap.Child(u, "Alias")).OfType<string>().Distinct().ToList();
        if (aliases.Count == 0) return null;
        return new EInvoiceRecipient(taxNumber, Soap.Child(users[0], "Title") ?? "", aliases);
    }

    public async Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default)
    {
        var invoice = document.Invoice;
        byte[] zip = Packaging.Zip(document);
        try
        {
            if (invoice.Profile == InvoiceProfile.Archive)
            {
                var body = await Call(O.Archive, "sendInvoice", new XElement(Arc + "sendInvoiceRequestType",
                    new XElement("senderID", invoice.Seller.TaxNumber),
                    new XElement("receiverID", invoice.Buyer.TaxNumber),
                    new XElement("docType", "XML"),
                    new XElement("fileName", invoice.Uuid.ToString().ToUpperInvariant()),
                    new XElement("hash", Packaging.Md5(zip)),
                    new XElement("binaryData", Convert.ToBase64String(zip)),
                    O.Branch is { Length: > 0 } branch
                        ? new XElement("customizationParams", new XElement("paramName", "BRANCH"), new XElement("paramValue", branch))
                        : null), cancellationToken);
                string? result = Soap.Find(body, "Result")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Result")?.Value
                    ?? Soap.Child(body, "Result");
                if (string.Equals(result, "FAIL", StringComparison.OrdinalIgnoreCase))
                    return new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Failed, Soap.Child(body, "Detail"));
                return new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Queued, Soap.Child(body, "Detail"));
            }

            var sent = await Call(O.Invoices, "sendUBL", new XElement(Ein + "sendUBLRequest",
                new XElement(Ein + "VKN_TCKN", invoice.Seller.TaxNumber),
                new XElement(Ein + "SenderIdentifier", O.SenderAlias),
                new XElement(Ein + "ReceiverIdentifier", document.RecipientAlias),
                new XElement(Ein + "DocType", "INVOICE"),
                new XElement(Ein + "DocData", Convert.ToBase64String(zip))), cancellationToken);
            return new EInvoiceSubmission(invoice.Uuid, Soap.Child(sent, "ID") ?? invoice.Number, EInvoiceStatus.Queued);
        }
        catch (IntegratorException e) when (e.Code is { } code && code.All(char.IsAsciiDigit))
        {
            // A numbered fault is a refusal of this document (3012: the number exists); faultcodes like "s:Server" are outages.
            return new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Failed, $"{e.Code}: {e.Message}");
        }
    }

    public async Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)
    {
        string id = uuid.ToString().ToUpperInvariant();
        try
        {
            var body = await Call(O.Invoices, "getInvoiceStatus", new XElement(Ein + "getInvoiceStatusRequest",
                new XElement(Ein + "InvoiceStatusRequest",
                    new XElement(Ein + "UUID", id), new XElement(Ein + "CustInvID", ""),
                    new XElement(Ein + "Identifier", O.SenderAlias), new XElement(Ein + "VKN_TCKN", O.TaxNumber),
                    new XElement(Ein + "Type", "OUTBOUND"))), cancellationToken);
            if (Soap.Find(body, "InvoiceStatusResponse") is { } state && Soap.Child(state, "StatusCode") is { } code)
            {
                var status = int.TryParse(code, out int gib) && GibCodes.Of(gib) is { } mapped ? mapped : EInvoiceStatus.Queued;
                // ARType is the buyer's answer to a TICARIFATURA.
                status = Soap.Child(state, "ARType")?.ToUpperInvariant() switch
                {
                    "KABUL" or "ACCEPTED" => EInvoiceStatus.Accepted,
                    "RED" or "REJECTED" => EInvoiceStatus.Rejected,
                    _ => status
                };
                return new EInvoiceSubmission(uuid, Soap.Child(state, "ID") ?? "", status, Soap.Child(state, "StatusDescription"));
            }
        }
        catch (IntegratorException)
        {
            // Unknown as an e-Fatura: try e-Arşiv.
        }

        try
        {
            var archive = await Call(O.Archive, "getStatus", new XElement(Arc + "getStatusRequestType",
                new XElement("UUID", id), new XElement("vkn", O.TaxNumber)), cancellationToken);
            string? detail = Soap.Child(archive, "Detail");
            var status = detail?.Contains("iptal", StringComparison.OrdinalIgnoreCase) == true ? EInvoiceStatus.Cancelled
                : Soap.Child(archive, "ReportUuid") is not null ? EInvoiceStatus.Sent
                : EInvoiceStatus.Queued;
            return new EInvoiceSubmission(uuid, Soap.Child(archive, "invoiceNumber") ?? "", status, detail);
        }
        catch (IntegratorException e) when (e.Code == "0")
        {
            return null;
        }
    }
}

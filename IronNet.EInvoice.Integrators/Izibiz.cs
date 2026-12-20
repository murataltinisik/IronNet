using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.EInvoice.Integrators;

/// <summary>Bound from "IronNet:Services:EInvoice:Izibiz": the web service user of the İzibiz portal.</summary>
public sealed class IzibizOptions : IValidatedOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>Your sender box ("urn:mail:defaultgb@…"); İzibiz uses the account's default when empty.</summary>
    public string? SenderAlias { get; set; }
    /// <summary>e-Arşiv type for every invoice: false NORMAL, true INTERNET (internet sales).</summary>
    public bool InternetSales { get; set; }
    /// <summary>Let İzibiz mail e-Arşiv invoices to the buyer's e-mail (the account needs the mail service).</summary>
    public bool MailArchiveInvoices { get; set; }
    public bool UseTest { get; set; }
    public string? AuthUrl { get; set; }
    public string? InvoiceUrl { get; set; }
    public string? ArchiveUrl { get; set; }

    internal string Auth => AuthUrl ?? (UseTest ? "https://efaturatest.izibiz.com.tr/AuthenticationWS" : "https://authenticationws.izibiz.com.tr/AuthenticationWS");
    internal string Invoices => InvoiceUrl ?? (UseTest ? "https://efaturatest.izibiz.com.tr/EInvoiceWS" : "https://efaturaws.izibiz.com.tr/EInvoiceWS");
    internal string Archive => ArchiveUrl ?? (UseTest ? "https://efaturatest.izibiz.com.tr/EIArchiveWS/EFaturaArchive" : "https://earsivws.izibiz.com.tr/EIArchiveWS/EFaturaArchive");

    public IEnumerable<string> Validate() => new OptionErrors().Required(Username, "Username").Required(Password, "Password");
}

/// <summary>
/// İzibiz: LoginRequest gives a session (8 hours) sent in REQUEST_HEADER; CheckUserRequest finds e-Fatura users,
/// SendInvoiceRequest sends e-Fatura, WriteToArchiveExtended e-Arşiv; GetInvoiceStatus / GetEArchiveInvoiceStatus report.
/// </summary>
public sealed class IzibizEInvoiceProvider(HttpClient http, IOptions<IzibizOptions> options) : IEInvoiceProvider
{
    private static readonly XNamespace Ns = "http://schemas.i2i.com/ei/wsdl";
    private static readonly XNamespace ArchiveNs = "http://schemas.i2i.com/ei/wsdl/archive";
    private static readonly SemaphoreSlim LoginLock = new(1, 1);
    private static string? _session;

    private IzibizOptions O => options.Value;

    internal static void ResetSession() => _session = null;

    private async Task<string> SessionAsync(CancellationToken ct)
    {
        if (_session is { } current) return current;
        await LoginLock.WaitAsync(ct);
        try
        {
            if (_session is { } again) return again;
            var body = await Soap.CallAsync(http, O.Auth, "", new XElement(Ns + "LoginRequest",
                Header("-1"), new XElement("USER_NAME", O.Username), new XElement("PASSWORD", O.Password)), ct);
            ThrowOnError(body);
            return _session = Soap.Child(body, "SESSION_ID") ?? throw new IntegratorException("İzibiz did not return a session.");
        }
        finally
        {
            LoginLock.Release();
        }
    }

    private static XElement Header(string session) => new("REQUEST_HEADER",
        new XElement("SESSION_ID", session), new XElement("APPLICATION_NAME", "IronNet"), new XElement("COMPRESSED", "N"));

    private static void ThrowOnError(XElement body)
    {
        if (Soap.Find(body, "ERROR_TYPE") is { } error)
            throw new IntegratorException(Soap.Child(error, "ERROR_SHORT_DES") ?? "İzibiz error", Soap.Child(error, "ERROR_CODE"));
    }

    /// <summary>Calls with the session; logs in again once when İzibiz says the session expired.</summary>
    private async Task<XElement> CallAsync(string url, Func<XElement, XElement> operation, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            string session = await SessionAsync(ct);
            var body = await Soap.CallAsync(http, url, "", operation(Header(session)), ct);
            try
            {
                ThrowOnError(body);
                return body;
            }
            catch (IntegratorException e) when (attempt == 0 && e.Code is "10002" or "10004")
            {
                Interlocked.CompareExchange(ref _session, null, session);
            }
        }
    }

    public async Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)
    {
        var body = await CallAsync(O.Auth, header => new XElement(Ns + "CheckUserRequest", header,
            new XElement("USER", new XElement("IDENTIFIER", taxNumber)), new XElement("DOCUMENT_TYPE", "INVOICE")), cancellationToken);
        // GB is the user's sender box, PK its inbox; invoices go to a PK alias.
        var users = Soap.All(body, "USER").Where(u => Soap.Child(u, "IDENTIFIER") == taxNumber).ToList();
        var inboxes = users.Where(u => Soap.Child(u, "UNIT") is null or "PK").Select(u => Soap.Child(u, "ALIAS")).OfType<string>().Distinct().ToList();
        if (inboxes.Count == 0) return null;
        return new EInvoiceRecipient(taxNumber, Soap.Child(users[0], "TITLE") ?? "", inboxes);
    }

    public async Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default)
    {
        var invoice = document.Invoice;
        try
        {
            if (invoice.Profile == InvoiceProfile.Archive)
            {
                bool mail = O.MailArchiveInvoices && !string.IsNullOrEmpty(invoice.Buyer.Email);
                await CallAsync(O.Archive, header => new XElement(ArchiveNs + "ArchiveInvoiceExtendedRequest", header,
                    new XElement("ArchiveInvoiceExtendedContent",
                        new XElement("INVOICE_PROPERTIES",
                            new XElement("EARSIV_FLAG", "Y"),
                            new XElement("EARSIV_PROPERTIES",
                                new XElement("EARSIV_TYPE", O.InternetSales ? "INTERNET" : "NORMAL"),
                                new XElement("SUB_STATUS", "NEW"),
                                new XElement("EARSIV_EMAIL_FLAG", mail ? "Y" : "N"),
                                mail ? new XElement("EARSIV_EMAIL", invoice.Buyer.Email) : null),
                            new XElement("INVOICE_CONTENT", Convert.ToBase64String(document.Xml))))), cancellationToken);
            }
            else
            {
                await CallAsync(O.Invoices, header => new XElement(Ns + "SendInvoiceRequest", header,
                    new XElement("SENDER", new XAttribute("vkn", invoice.Seller.TaxNumber), O.SenderAlias is { } gb ? new XAttribute("alias", gb) : null),
                    new XElement("RECEIVER", new XAttribute("vkn", invoice.Buyer.TaxNumber),
                        document.RecipientAlias is { } pk ? new XAttribute("alias", pk) : null),
                    new XElement("INVOICE", new XElement("CONTENT", Convert.ToBase64String(document.Xml)))), cancellationToken);
            }
            return new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Queued);
        }
        catch (IntegratorException e) when (e.Code is not null && e.Code is not ("10002" or "10004" or "-1" or "10001"))
        {
            // The document was refused (schematron, duplicate number…): a result, not an outage.
            return new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Failed, $"{e.Code}: {e.Message}");
        }
    }

    public async Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)
    {
        string id = uuid.ToString().ToUpperInvariant();
        try
        {
            var body = await CallAsync(O.Invoices, header => new XElement(Ns + "GetInvoiceStatusRequest", header,
                new XElement("INVOICE", new XAttribute("UUID", id))), cancellationToken);
            if (Soap.Find(body, "INVOICE_STATUS") is { } state)
            {
                string? status = Soap.Child(state, "STATUS");
                int? gib = int.TryParse(Soap.Child(state, "GIB_STATUS_CODE"), out int g) ? g : null;
                return new EInvoiceSubmission(uuid, Soap.Attr(state, "ID") ?? "", InvoiceState(status, gib),
                    Soap.Child(state, "GIB_STATUS_DESCRIPTION") ?? Soap.Child(state, "STATUS_DESCRIPTION") ?? status);
            }
        }
        catch (IntegratorException e) when (e.Code == "10008")
        {
            // Not an e-Fatura: ask the e-Arşiv service.
        }

        var archive = await CallAsync(O.Archive, header => new XElement(ArchiveNs + "GetEArchiveInvoiceStatusRequest", header,
            new XElement("UUID", id)), cancellationToken);
        var head = Soap.Find(archive, "HEADER");
        if (head is null || !int.TryParse(Soap.Child(head, "STATUS"), out int code) || code == 200) return null;
        var mapped = code switch
        {
            130 => EInvoiceStatus.Sent,
            150 => EInvoiceStatus.Cancelled,
            _ => EInvoiceStatus.Queued
        };
        return new EInvoiceSubmission(uuid, Soap.Child(head, "INVOICE_ID") ?? "", mapped, Soap.Child(head, "STATUS_DESC"));
    }

    /// <summary>İzibiz's STATUS is "{STEP} - {SUBSTATUS}" (e.g. "SEND - SUCCEED", "ACCEPTED - SUCCEED").</summary>
    internal static EInvoiceStatus InvoiceState(string? status, int? gibCode)
    {
        string s = (status ?? "").ToUpperInvariant();
        if (s.Contains("ACCEPT") && !s.Contains("FAIL")) return EInvoiceStatus.Accepted;
        if (s.Contains("REJECT") && !s.Contains("FAIL")) return EInvoiceStatus.Rejected;
        if (s.Contains("FAIL") || s.Contains("ERROR") || s.Contains("TIMEOUT")) return EInvoiceStatus.Failed;
        if (gibCode is { } code && GibCodes.Of(code) is { } fromGib) return fromGib;
        if (s.Contains("WAIT_APPLICATION_RESPONSE") || s.Contains("WAIT_SYSTEM_RESPONSE")) return EInvoiceStatus.Delivered;
        if (s.StartsWith("SEND")) return EInvoiceStatus.Sent;
        return EInvoiceStatus.Queued;
    }
}

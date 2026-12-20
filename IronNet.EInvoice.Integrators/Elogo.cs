using System.Xml.Linq;
using IronNet.Core.Options;
using Microsoft.Extensions.Options;

namespace IronNet.EInvoice.Integrators;

/// <summary>Bound from "IronNet:Services:EInvoice:Elogo": the eLogo (Logo e-Dönüşüm) web service user.</summary>
public sealed class ElogoOptions : IValidatedOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public bool UseTest { get; set; }
    public string? Url { get; set; }

    internal string Endpoint => Url ?? (UseTest ? "https://pb-demo.elogo.com.tr/PostBoxService.svc" : "https://pb.elogo.com.tr/PostBoxService.svc");

    public IEnumerable<string> Validate() => new OptionErrors().Required(Username, "Username").Required(Password, "Password");
}

/// <summary>
/// eLogo PostBoxService: Login gives a session id; SendDocument takes the zipped UBL with DOCUMENTTYPE=EINVOICE|EARCHIVE
/// (eLogo signs and envelopes it), CheckGibUser finds e-Fatura users, GetDocumentStatus reports GİB's codes.
/// </summary>
public sealed class ElogoEInvoiceProvider(HttpClient http, IOptions<ElogoOptions> options) : IEInvoiceProvider
{
    private static readonly XNamespace Tem = "http://tempuri.org/";
    private static readonly XNamespace Efat = "http://schemas.datacontract.org/2004/07/eFaturaWebService";
    private static readonly XNamespace Arr = "http://schemas.microsoft.com/2003/10/Serialization/Arrays";
    private static readonly SemaphoreSlim LoginLock = new(1, 1);
    private static string? _session;

    private ElogoOptions O => options.Value;

    internal static void ResetSession() => _session = null;

    private Task<XElement> Raw(string operation, XElement request, CancellationToken ct)
        => Soap.CallAsync(http, O.Endpoint, "http://tempuri.org/IPostBoxService/" + operation, request, ct);

    private async Task<string> SessionAsync(CancellationToken ct)
    {
        if (_session is { } current) return current;
        await LoginLock.WaitAsync(ct);
        try
        {
            if (_session is { } again) return again;
            var body = await Raw("Login", new XElement(Tem + "Login", new XElement(Tem + "login",
                new XElement(Efat + "appStr", "IronNet"), new XElement(Efat + "passWord", O.Password),
                new XElement(Efat + "source", ""), new XElement(Efat + "userName", O.Username), new XElement(Efat + "version", "1"))), ct);
            if (!string.Equals(Soap.Child(body, "LoginResult"), "true", StringComparison.OrdinalIgnoreCase))
                throw new IntegratorException("eLogo refused the user name or password.");
            return _session = Soap.Child(body, "sessionID") ?? throw new IntegratorException("eLogo did not return a session.");
        }
        finally
        {
            LoginLock.Release();
        }
    }

    private static XElement Params(params string?[] values) => new(Tem + "paramList",
        values.OfType<string>().Select(v => new XElement(Arr + "string", v)));

    /// <summary>The operation with the session; resultCode -2 means log in again (once).</summary>
    private async Task<(XElement Body, int Code, string? Message)> CallAsync(string operation, Func<string, XElement> request, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            string session = await SessionAsync(ct);
            var body = await Raw(operation, request(session), ct);
            var result = Soap.Find(body, operation + "Result");
            int code = int.TryParse(Soap.Child(result, "resultCode"), out int c) ? c : 1;
            if (code == -2 && attempt == 0)
            {
                Interlocked.CompareExchange(ref _session, null, session);
                continue;
            }
            return (body, code, Soap.Child(result, "resultMsg"));
        }
    }

    public async Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)
    {
        var (body, code, message) = await CallAsync("CheckGibUser", session => new XElement(Tem + "CheckGibUser",
            new XElement(Tem + "sessionID", session), new XElement(Tem + "vknTcknList", new XElement(Arr + "string", taxNumber))), cancellationToken);
        if (code == -1) throw new IntegratorException(message ?? "eLogo could not check the user.", "-1");
        var inbox = Soap.All(body, "InvoicePkList").SelectMany(list => Soap.All(list, "GibUserInfoType"))
            .Where(u => Soap.Child(u, "Identifier") == taxNumber).ToList();
        var aliases = inbox.Select(u => Soap.Child(u, "Alias")).OfType<string>().Distinct().ToList();
        if (aliases.Count == 0) return null;
        return new EInvoiceRecipient(taxNumber, Soap.Child(inbox[0], "Title") ?? "", aliases);
    }

    public async Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default)
    {
        var invoice = document.Invoice;
        bool archive = invoice.Profile == InvoiceProfile.Archive;
        byte[] zip = Packaging.Zip(document);
        var (_, code, message) = await CallAsync("SendDocument", session => new XElement(Tem + "SendDocument",
            new XElement(Tem + "sessionID", session),
            Params("DOCUMENTTYPE=" + (archive ? "EARCHIVE" : "EINVOICE"), archive || document.RecipientAlias is null ? null : "ALIAS=" + document.RecipientAlias, "SIGNED=0"),
            // DataContract members are in alphabetical order; WCF rejects any other.
            new XElement(Tem + "document",
                new XElement(Efat + "binaryData", new XElement(Efat + "Value", Convert.ToBase64String(zip))),
                new XElement(Efat + "fileName", invoice.Uuid.ToString().ToUpperInvariant() + ".zip"),
                new XElement(Efat + "hash", Packaging.Md5(zip)))), cancellationToken);
        return code == 1
            ? new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Queued, message)
            : new EInvoiceSubmission(invoice.Uuid, invoice.Number, EInvoiceStatus.Failed, message ?? $"eLogo answered {code}.");
    }

    public async Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)
    {
        foreach (string type in new[] { "EINVOICE", "EARCHIVE" })
        {
            var (body, code, message) = await CallAsync("GetDocumentStatus", session => new XElement(Tem + "GetDocumentStatus",
                new XElement(Tem + "sessionID", session), new XElement(Tem + "uuid", uuid.ToString().ToUpperInvariant()),
                Params("DOCUMENTTYPE=" + type)), cancellationToken);
            var info = Soap.Find(body, "statusInfo");
            int gib = int.TryParse(Soap.Child(info, "code"), out int g) ? g : 0;
            if (code == 0 || info is null || gib == 0) continue;     // not this kind of document, or not processed yet
            if (code == -1) throw new IntegratorException(message ?? "eLogo could not read the status.", "-1");

            string number = Soap.All(body, "string").Select(s => s.Value)
                .FirstOrDefault(s => s.StartsWith("ElementId=", StringComparison.OrdinalIgnoreCase))?["ElementId=".Length..] ?? "";
            bool cancelled = string.Equals(Soap.Child(info, "isCancel"), "true", StringComparison.OrdinalIgnoreCase);
            return new EInvoiceSubmission(uuid, number, State(gib, Soap.Child(info, "status"), cancelled, type == "EARCHIVE"), Soap.Child(info, "description"));
        }
        return null;
    }

    /// <summary>status: 1 in progress, 2 done, -1 failed; code is GİB's (1000…1300) or eLogo's own (10…50).</summary>
    internal static EInvoiceStatus State(int code, string? status, bool cancelled, bool archive)
    {
        if (cancelled) return EInvoiceStatus.Cancelled;
        if (status == "-1") return EInvoiceStatus.Failed;
        if (GibCodes.Of(code) is { } fromGib) return fromGib;
        if (code == 50) return EInvoiceStatus.Sent;
        if (status == "2") return archive ? EInvoiceStatus.Sent : EInvoiceStatus.Delivered;
        return EInvoiceStatus.Queued;
    }
}

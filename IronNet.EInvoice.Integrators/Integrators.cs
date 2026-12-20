using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace IronNet.EInvoice.Integrators;

/// <summary>The integrator could not be reached, refused the credentials or answered with a fault.</summary>
public sealed class IntegratorException(string message, string? code = null) : Exception(message)
{
    /// <summary>The integrator's own error code, when it sent one.</summary>
    public string? Code { get; } = code;
}

/// <summary>SOAP 1.1 calls without generated proxies.</summary>
internal static class Soap
{
    public static readonly XNamespace Envelope = "http://schemas.xmlsoap.org/soap/envelope/";

    public static async Task<XElement> CallAsync(HttpClient http, string url, string? action, XElement operation, CancellationToken ct,
        XElement? header = null, string? basicAuth = null)
    {
        var document = new XDocument(new XElement(Envelope + "Envelope", new XAttribute(XNamespace.Xmlns + "soap", Envelope),
            header is null ? null : new XElement(Envelope + "Header", header),
            new XElement(Envelope + "Body", operation)));
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(document.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        if (action is not null) request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{action}\"");
        if (basicAuth is not null) request.Headers.Authorization = new("Basic", basicAuth);

        string text;
        try
        {
            using var response = await http.SendAsync(request, ct);
            text = await response.Content.ReadAsStringAsync(ct);
            if (text.Length == 0 && !response.IsSuccessStatusCode)
                throw new IntegratorException($"The integrator answered {(int)response.StatusCode}.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new IntegratorException($"The integrator could not be reached ({e.Message}).");
        }

        XDocument answer;
        try
        {
            answer = XDocument.Parse(text);
        }
        catch (System.Xml.XmlException)
        {
            throw new IntegratorException("The integrator answered with something that is not SOAP.");
        }
        var body = answer.Root?.Element(Envelope + "Body") ?? throw new IntegratorException("The integrator's answer has no SOAP body.");
        if (body.Element(Envelope + "Fault") is { } fault)
        {
            // Sovos and others put their own code in the fault detail.
            var detail = fault.Element("detail");
            throw new IntegratorException(Child(detail, "Message") ?? Child(fault, "faultstring") ?? "SOAP fault",
                Child(detail, "Code") ?? Child(fault, "faultcode"));
        }
        return body;
    }

    /// <summary>The first descendant with this local name, whatever its namespace.</summary>
    public static XElement? Find(XContainer? node, string name) => node?.Descendants().FirstOrDefault(e => e.Name.LocalName == name);

    public static IEnumerable<XElement> All(XContainer? node, string name) => node?.Descendants().Where(e => e.Name.LocalName == name) ?? [];

    public static string? Child(XContainer? node, string name) => Find(node, name)?.Value is { Length: > 0 } v ? v.Trim() : null;

    public static string? Attr(XElement? node, string name) => node?.Attribute(name)?.Value is { Length: > 0 } v ? v : null;
}

internal static class Packaging
{
    /// <summary>The UBL document in a zip with one entry, "{uuid}.xml", as integrators expect it.</summary>
    public static byte[] Zip(EInvoiceDocument document, string? entryName = null)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry(entryName ?? document.Invoice.Uuid.ToString().ToUpperInvariant() + ".xml", CompressionLevel.Optimal);
            using var target = entry.Open();
            target.Write(document.Xml);
        }
        return stream.ToArray();
    }

    public static string Md5(byte[] data) => Convert.ToHexStringLower(MD5.HashData(data));

    public static string Basic(string user, string password) => Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + password));
}

/// <summary>GİB's envelope codes (1000…1300), which most integrators pass on.</summary>
internal static class GibCodes
{
    public static EInvoiceStatus? Of(int code) => code switch
    {
        1300 => EInvoiceStatus.Delivered,
        1200 or 1220 => EInvoiceStatus.Sent,
        1000 or 1100 => EInvoiceStatus.Queued,
        >= 1110 and < 1300 => EInvoiceStatus.Failed,
        _ => null
    };
}

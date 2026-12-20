using System.Net;
using System.Text;
using System.Xml.Linq;
using IronNet.Turkiye;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IronNet.Tests;

public class MernisTests
{
    private sealed class FakeNvi(Func<XElement, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string? Action, XElement Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = XDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).Descendants(XName.Get("TCKimlikNoDogrula", "http://tckimlik.nvi.gov.tr/WS")).Single();
            Requests.Add((request.Headers.GetValues("SOAPAction").Single(), body));
            return answer(body);
        }
    }

    private static HttpResponseMessage Result(bool value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($"""
            <?xml version="1.0" encoding="utf-8"?>
            <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body>
            <TCKimlikNoDogrulaResponse xmlns="http://tckimlik.nvi.gov.tr/WS"><TCKimlikNoDogrulaResult>{(value ? "true" : "false")}</TCKimlikNoDogrulaResult></TCKimlikNoDogrulaResponse>
            </soap:Body></soap:Envelope>
            """, Encoding.UTF8, "text/xml")
    };

    private static IIdentityVerifier Verifier(HttpMessageHandler handler)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddIronNetMernis();
        services.AddHttpClient(MernisIdentityVerifier.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        return services.BuildServiceProvider().GetRequiredService<IIdentityVerifier>();
    }

    [Fact]
    public async Task Sends_upper_case_turkish_names_and_reads_the_answer()
    {
        XNamespace ns = "http://tckimlik.nvi.gov.tr/WS";
        var nvi = new FakeNvi(body => Result(body.Element(ns + "Soyad")!.Value == "IŞIK"));
        var verifier = Verifier(nvi);

        Assert.Equal(IdentityCheck.Verified, await verifier.VerifyAsync(new IdentityQuery("10000000146", "  ayşe   gül ", "ışık", 1990)));
        Assert.Equal(IdentityCheck.NotMatched, await verifier.VerifyAsync(new IdentityQuery("10000000146", "Ayşe", "Yılmaz", 1990)));

        var (action, sent) = nvi.Requests[0];
        Assert.Equal("\"http://tckimlik.nvi.gov.tr/WS/TCKimlikNoDogrula\"", action);
        Assert.Equal("10000000146", sent.Element(ns + "TCKimlikNo")!.Value);
        Assert.Equal("AYŞE GÜL", sent.Element(ns + "Ad")!.Value);
        Assert.Equal("1990", sent.Element(ns + "DogumYili")!.Value);
    }

    [Fact]
    public async Task Invalid_numbers_are_not_sent_and_failures_are_unavailable()
    {
        var nvi = new FakeNvi(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("<html>error</html>") });
        var verifier = Verifier(nvi);
        Assert.Equal(IdentityCheck.InvalidNumber, await verifier.VerifyAsync(new IdentityQuery("12345678901", "A", "B", 1990)));
        Assert.Empty(nvi.Requests);
        Assert.Equal(IdentityCheck.Unavailable, await verifier.VerifyAsync(new IdentityQuery("10000000146", "A", "B", 1990)));
    }

    [Fact]
    public void Names_are_escaped()
        => Assert.Contains("<Ad>A&amp;B &lt;X&gt;</Ad>", MernisIdentityVerifier.Envelope(new IdentityQuery("10000000146", "a&b <x>", "c", 1990)));
}

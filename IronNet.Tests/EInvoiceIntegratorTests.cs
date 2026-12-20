using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using IronNet.EInvoice;
using IronNet.EInvoice.Integrators;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

using EInvoiceModel = IronNet.EInvoice;

public class EInvoiceIntegratorTests
{
    private sealed class Fake(Func<HttpRequestMessage, string, string> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = await request.Content!.ReadAsStringAsync(ct);
            Calls.Add((request, body));
            string text = answer(request, body);
            return new HttpResponseMessage(text.Contains(":Fault>") ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
            {
                Content = new StringContent(text, Encoding.UTF8, "text/xml")
            };
        }

        public XElement Operation(int call) => XDocument.Parse(Calls[call].Body).Root!.Elements().Last().Elements().Single();
        public XElement? Header(int call) => XDocument.Parse(Calls[call].Body).Root!.Elements().First(e => e.Name.LocalName is "Header" or "Body") is { Name.LocalName: "Header" } h ? h : null;
    }

    private static string Soap(string inner) => $"""<S:Envelope xmlns:S="http://schemas.xmlsoap.org/soap/envelope/"><S:Body>{inner}</S:Body></S:Envelope>""";

    private static string? Value(XElement node, string name) => node.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    private static readonly InvoiceParty Seller = new()
    {
        TaxNumber = "4840847211", Name = "IronNet Yazılım A.Ş.", TaxOffice = "Kadıköy", Street = "Bağdat Cad.", BuildingNumber = "10",
        District = "Kadıköy", City = "İstanbul"
    };

    private static EInvoiceDocument Document(InvoiceProfile profile, string? alias = "urn:mail:defaultpk@izibiz.com.tr")
    {
        var buyer = profile == InvoiceProfile.Archive
            ? new InvoiceParty { TaxNumber = "10000000146", FirstName = "Ayşe", LastName = "Yılmaz", District = "Konak", City = "İzmir", Email = "ayse@example.com" }
            : new InvoiceParty { TaxNumber = "9876543210", Name = "Örnek Ticaret Ltd. Şti.", TaxOffice = "Çankaya", District = "Çankaya", City = "Ankara" };
        var invoice = new EInvoiceModel.Invoice
        {
            Number = "IRN2026000000001",
            Uuid = Guid.Parse("3f2b8c5e-1a2b-4c3d-9e8f-0a1b2c3d4e5f"),
            IssueDate = new DateOnly(2026, 12, 18),
            Profile = profile,
            Seller = Seller,
            Buyer = buyer,
            Lines = [new EInvoiceModel.InvoiceLine { Name = "Yazılım lisansı", Quantity = 1, UnitPrice = 1000, VatRate = 20 }]
        };
        return new EInvoiceService(new InMemoryEInvoiceProvider()).Prepare(invoice, profile == InvoiceProfile.Archive ? null : alias);
    }

    private static string UblId(byte[] xml) => XDocument.Parse(Encoding.UTF8.GetString(xml).TrimStart('\uFEFF')).Root!
        .Elements().First(e => e.Name.LocalName == "ID").Value;

    private static byte[] Unzip(string base64, out string entryName)
    {
        using var zip = new ZipArchive(new MemoryStream(Convert.FromBase64String(base64)));
        var entry = zip.Entries.Single();
        entryName = entry.FullName;
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    [Fact]
    public async Task Izibiz_logs_in_once_finds_users_sends_and_logs_in_again_when_the_session_ends()
    {
        IzibizEInvoiceProviderReset();
        int logins = 0;
        bool expired = false;
        var fake = new Fake((_, body) =>
        {
            if (body.Contains("LoginRequest")) return Soap($"""<ns:LoginResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl"><SESSION_ID>S{++logins}</SESSION_ID></ns:LoginResponse>""");
            if (body.Contains("CheckUserRequest")) return Soap("""<ns:CheckUserResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl"><USER><IDENTIFIER>9876543210</IDENTIFIER><ALIAS>urn:mail:defaultgb@ornek.com</ALIAS><TITLE>ÖRNEK TİCARET</TITLE><UNIT>GB</UNIT></USER><USER><IDENTIFIER>9876543210</IDENTIFIER><ALIAS>urn:mail:defaultpk@ornek.com</ALIAS><TITLE>ÖRNEK TİCARET</TITLE><UNIT>PK</UNIT></USER></ns:CheckUserResponse>""");
            if (body.Contains("SendInvoiceRequest") && !expired)
            {
                expired = true;
                return Soap("""<ns:SendInvoiceResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl"><ERROR_TYPE><ERROR_CODE>10004</ERROR_CODE><ERROR_SHORT_DES>Geçersiz oturum</ERROR_SHORT_DES></ERROR_TYPE></ns:SendInvoiceResponse>""");
            }
            return Soap("""<ns:SendInvoiceResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl"><REQUEST_RETURN><RETURN_CODE>0</RETURN_CODE></REQUEST_RETURN></ns:SendInvoiceResponse>""");
        });
        var izibiz = new IzibizEInvoiceProvider(new HttpClient(fake), Options.Create(new IzibizOptions
        {
            Username = "u", Password = "p", UseTest = true, SenderAlias = "urn:mail:defaultgb@izibiz.com.tr"
        }));

        var user = await izibiz.FindRecipientAsync("9876543210");
        Assert.Equal(["urn:mail:defaultpk@ornek.com"], user!.Aliases);
        Assert.Equal("ÖRNEK TİCARET", user.Title);
        var login = fake.Operation(0);
        Assert.Equal(XName.Get("LoginRequest", "http://schemas.i2i.com/ei/wsdl"), login.Name);
        Assert.Equal("-1", Value(login, "SESSION_ID"));
        Assert.Equal("https://efaturatest.izibiz.com.tr/AuthenticationWS", fake.Calls[0].Request.RequestUri!.ToString());
        Assert.Equal("S1", Value(fake.Operation(1), "SESSION_ID"));

        var sent = await izibiz.SendAsync(Document(InvoiceProfile.Basic, "urn:mail:defaultpk@ornek.com"));
        Assert.Equal(EInvoiceStatus.Queued, sent.Status);
        Assert.Equal(2, logins);
        var send = fake.Operation(fake.Calls.Count - 1);
        Assert.Equal("S2", Value(send, "SESSION_ID"));
        Assert.Equal("N", Value(send, "COMPRESSED"));
        Assert.Equal("4840847211", send.Element("SENDER")!.Attribute("vkn")!.Value);
        Assert.Equal("urn:mail:defaultgb@izibiz.com.tr", send.Element("SENDER")!.Attribute("alias")!.Value);
        Assert.Equal("urn:mail:defaultpk@ornek.com", send.Element("RECEIVER")!.Attribute("alias")!.Value);
        Assert.Equal("IRN2026000000001", UblId(Convert.FromBase64String(Value(send, "CONTENT")!)));
        Assert.EndsWith("/EInvoiceWS", fake.Calls[^1].Request.RequestUri!.ToString());
    }

    private static void IzibizEInvoiceProviderReset() => typeof(IzibizEInvoiceProvider)
        .GetMethod("ResetSession", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null);

    private static void ElogoReset() => typeof(ElogoEInvoiceProvider)
        .GetMethod("ResetSession", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null);

    [Fact]
    public async Task Izibiz_sends_e_arsiv_refusals_are_results_and_status_falls_back_to_the_archive()
    {
        IzibizEInvoiceProviderReset();
        var fake = new Fake((_, body) => body switch
        {
            _ when body.Contains("LoginRequest") => Soap("""<ns:LoginResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl"><SESSION_ID>S</SESSION_ID></ns:LoginResponse>"""),
            _ when body.Contains("ArchiveInvoiceExtendedRequest") => Soap("""<ns:ArchiveInvoiceExtendedResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl/archive"><ERROR_TYPE><ERROR_CODE>10009</ERROR_CODE><ERROR_SHORT_DES>Belge daha önce gönderilmiş</ERROR_SHORT_DES></ERROR_TYPE></ns:ArchiveInvoiceExtendedResponse>"""),
            _ when body.Contains("GetInvoiceStatusRequest") => Soap("""<ns:GetInvoiceStatusResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl"><ERROR_TYPE><ERROR_CODE>10008</ERROR_CODE><ERROR_SHORT_DES>Kayıt bulunamadı</ERROR_SHORT_DES></ERROR_TYPE></ns:GetInvoiceStatusResponse>"""),
            _ => Soap("""<ns:GetEArchiveInvoiceStatusResponse xmlns:ns="http://schemas.i2i.com/ei/wsdl/archive"><INVOICE><HEADER><INVOICE_ID>IRN2026000000001</INVOICE_ID><STATUS>130</STATUS><STATUS_DESC>RAPORLANDI</STATUS_DESC></HEADER></INVOICE></ns:GetEArchiveInvoiceStatusResponse>""")
        });
        var izibiz = new IzibizEInvoiceProvider(new HttpClient(fake), Options.Create(new IzibizOptions { Username = "u", Password = "p", MailArchiveInvoices = true }));
        var document = Document(InvoiceProfile.Archive);

        var refused = await izibiz.SendAsync(document);
        Assert.Equal(EInvoiceStatus.Failed, refused.Status);
        Assert.StartsWith("10009", refused.Message);
        var write = fake.Operation(1);
        Assert.Equal("http://schemas.i2i.com/ei/wsdl/archive", write.Name.NamespaceName);
        Assert.Equal("Y", Value(write, "EARSIV_FLAG"));
        Assert.Equal("NORMAL", Value(write, "EARSIV_TYPE"));
        Assert.Equal("ayse@example.com", Value(write, "EARSIV_EMAIL"));
        Assert.Equal("https://earsivws.izibiz.com.tr/EIArchiveWS/EFaturaArchive", fake.Calls[1].Request.RequestUri!.ToString());

        var state = await izibiz.GetStatusAsync(document.Invoice.Uuid);
        Assert.Equal(EInvoiceStatus.Sent, state!.Status);
        Assert.Equal("IRN2026000000001", state.Number);
        Assert.Equal("3F2B8C5E-1A2B-4C3D-9E8F-0A1B2C3D4E5F", fake.Operation(2).Element("INVOICE")!.Attribute("UUID")!.Value);
    }

    [Theory]
    [InlineData("SEND - SUCCEED", 1300, EInvoiceStatus.Delivered)]
    [InlineData("SEND - WAIT_GIB_RESPONSE", null, EInvoiceStatus.Sent)]
    [InlineData("ACCEPTED - SUCCEED", 1300, EInvoiceStatus.Accepted)]
    [InlineData("REJECTED - SUCCEED", 1300, EInvoiceStatus.Rejected)]
    [InlineData("SEND - FAILED", null, EInvoiceStatus.Failed)]
    [InlineData("SEND - SUCCEED", 1150, EInvoiceStatus.Failed)]
    [InlineData("PACKAGE - PROCESSING", null, EInvoiceStatus.Queued)]
    public void Izibiz_states(string status, int? gib, EInvoiceStatus expected)
        => Assert.Equal(expected, (EInvoiceStatus)typeof(IzibizEInvoiceProvider).GetMethod("InvoiceState",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [status, gib])!);

    [Fact]
    public async Task Uyumsoft_puts_the_ubl_inline_with_a_username_token()
    {
        var fake = new Fake((request, body) => request.Headers.GetValues("SOAPAction").Single() switch
        {
            "\"http://tempuri.org/IIntegration/GetUserAliasses\"" => Soap("""<GetUserAliassesResponse xmlns="http://tempuri.org/"><GetUserAliassesResult IsSucceded="true"><Value><Definition Identifier="9876543210" Title="ÖRNEK TİCARET"/><ReceiverboxAliases Alias="urn:mail:defaultpk@ornek.com" Enabled="true" Type="1"/><ReceiverboxAliases Alias="urn:mail:eskipk@ornek.com" Enabled="false" Type="1"/><SenderboxAliases Alias="urn:mail:defaultgb@ornek.com" Enabled="true" Type="1"/></Value></GetUserAliassesResult></GetUserAliassesResponse>"""),
            "\"http://tempuri.org/IIntegration/SendInvoice\"" => body.Contains("eArchive")
                ? Soap("""<SendInvoiceResponse xmlns="http://tempuri.org/"><SendInvoiceResult IsSucceded="false" Message="Fatura numarası daha önce kullanılmış"/></SendInvoiceResponse>""")
                : Soap("""<SendInvoiceResponse xmlns="http://tempuri.org/"><SendInvoiceResult IsSucceded="true"><Value Id="3f2b8c5e-1a2b-4c3d-9e8f-0a1b2c3d4e5f" Number="IRN2026000000001" InvoiceScenario="Basic"/></SendInvoiceResult></SendInvoiceResponse>"""),
            _ => Soap("""<QueryOutboxInvoiceStatusResponse xmlns="http://tempuri.org/"><QueryOutboxInvoiceStatusResult IsSucceded="true"><Value Status="Approved" StatusCode="1300" InvoiceId="3f2b8c5e-1a2b-4c3d-9e8f-0a1b2c3d4e5f" Message="Başarıyla tamamlandı"/></QueryOutboxInvoiceStatusResult></QueryOutboxInvoiceStatusResponse>""")
        });
        var uyumsoft = new UyumsoftEInvoiceProvider(new HttpClient(fake), Options.Create(new UyumsoftOptions { Username = "Uyumsoft", Password = "Uyumsoft", UseTest = true }));

        var user = await uyumsoft.FindRecipientAsync("9876543210");
        Assert.Equal(["urn:mail:defaultpk@ornek.com"], user!.Aliases);
        Assert.Equal("ÖRNEK TİCARET", user.Title);
        XNamespace wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
        var security = fake.Header(0)!.Element(wsse + "Security")!;
        Assert.Equal("Uyumsoft", security.Descendants(wsse + "Username").Single().Value);
        Assert.Single(security.Descendants().Where(e => e.Name.LocalName == "Timestamp"));
        Assert.Equal("https://efatura-test.uyumsoft.com.tr/Services/Integration", fake.Calls[0].Request.RequestUri!.ToString());

        var sent = await uyumsoft.SendAsync(Document(InvoiceProfile.Basic, "urn:mail:defaultpk@ornek.com"));
        Assert.Equal(EInvoiceStatus.Queued, sent.Status);
        XNamespace tem = "http://tempuri.org/", cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        var info = fake.Operation(1).Descendants(tem + "InvoiceInfo").Single();
        Assert.Equal("IRN2026000000001", info.Attribute("LocalDocumentId")!.Value);
        var invoice = info.Element(tem + "Invoice")!;
        Assert.Equal("IRN2026000000001", invoice.Element(cbc + "ID")!.Value);
        Assert.Equal("TEMELFATURA", invoice.Element(cbc + "ProfileID")!.Value);
        Assert.Equal("urn:mail:defaultpk@ornek.com", info.Element(tem + "TargetCustomer")!.Attribute("Alias")!.Value);
        Assert.Equal("eInvoice", info.Element(tem + "Scenario")!.Value);
        Assert.Equal(["Invoice", "TargetCustomer", "Scenario", "CreateDateUtc"], info.Elements().Select(e => e.Name.LocalName));

        var refused = await uyumsoft.SendAsync(Document(InvoiceProfile.Archive));
        Assert.Equal(EInvoiceStatus.Failed, refused.Status);
        Assert.Equal("Fatura numarası daha önce kullanılmış", refused.Message);
        var archive = fake.Operation(2).Descendants(tem + "InvoiceInfo").Single();
        Assert.Equal("Electronic", archive.Element(tem + "EArchiveInvoiceInfo")!.Attribute("DeliveryType")!.Value);
        Assert.Null(archive.Element(tem + "TargetCustomer")!.Attribute("Alias"));

        var state = await uyumsoft.GetStatusAsync(sent.Uuid);
        Assert.Equal(EInvoiceStatus.Delivered, state!.Status);
    }

    [Fact]
    public async Task Elogo_sends_the_zipped_ubl_with_its_hash_and_reads_gib_codes()
    {
        ElogoReset();
        int logins = 0;
        bool expired = false;
        var fake = new Fake((request, body) => request.Headers.GetValues("SOAPAction").Single() switch
        {
            "\"http://tempuri.org/IPostBoxService/Login\"" => Soap($"""<LoginResponse xmlns="http://tempuri.org/"><LoginResult>true</LoginResult><sessionID>E{++logins}</sessionID></LoginResponse>"""),
            "\"http://tempuri.org/IPostBoxService/SendDocument\"" when !expired && (expired = true) =>
                Soap("""<SendDocumentResponse xmlns="http://tempuri.org/"><SendDocumentResult xmlns:a="http://schemas.datacontract.org/2004/07/eFaturaWebService"><a:resultCode>-2</a:resultCode><a:resultMsg>Tekrar Oturum Açınız.</a:resultMsg></SendDocumentResult></SendDocumentResponse>"""),
            "\"http://tempuri.org/IPostBoxService/SendDocument\"" => Soap("""<SendDocumentResponse xmlns="http://tempuri.org/"><SendDocumentResult xmlns:a="http://schemas.datacontract.org/2004/07/eFaturaWebService"><a:resultCode>1</a:resultCode><a:resultMsg>Başarılı</a:resultMsg></SendDocumentResult><refId>74008354</refId></SendDocumentResponse>"""),
            "\"http://tempuri.org/IPostBoxService/CheckGibUser\"" => Soap("""<CheckGibUserResponse xmlns="http://tempuri.org/"><CheckGibUserResult xmlns:a="http://schemas.datacontract.org/2004/07/eFaturaWebService"><a:resultCode>1</a:resultCode></CheckGibUserResult><userList xmlns:a="http://schemas.datacontract.org/2004/07/eFaturaWebService"><a:GibUserType><a:InvoiceGbList><a:GibUserInfoType><a:Alias>urn:mail:defaultgb@ornek.com</a:Alias><a:Identifier>9876543210</a:Identifier></a:GibUserInfoType></a:InvoiceGbList><a:InvoicePkList><a:GibUserInfoType><a:Alias>urn:mail:defaultpk@ornek.com</a:Alias><a:Identifier>9876543210</a:Identifier><a:Title>ÖRNEK TİCARET</a:Title></a:GibUserInfoType></a:InvoicePkList></a:GibUserType></userList></CheckGibUserResponse>"""),
            _ => Soap("""<GetDocumentStatusResponse xmlns="http://tempuri.org/"><GetDocumentStatusResult xmlns:a="http://schemas.datacontract.org/2004/07/eFaturaWebService"><a:outputList xmlns:b="http://schemas.microsoft.com/2003/10/Serialization/Arrays"><b:string>ElementId=IRN2026000000001</b:string></a:outputList><a:resultCode>1</a:resultCode></GetDocumentStatusResult><statusInfo xmlns:a="http://schemas.datacontract.org/2004/07/eFaturaWebService"><a:code>1300</a:code><a:description>(GIB) BASARIYLA TAMAMLANDI</a:description><a:isCancel>false</a:isCancel><a:status>2</a:status></statusInfo></GetDocumentStatusResponse>""")
        });
        var elogo = new ElogoEInvoiceProvider(new HttpClient(fake), Options.Create(new ElogoOptions { Username = "ELOGOGIB", Password = "123456", UseTest = true }));

        Assert.Equal(["urn:mail:defaultpk@ornek.com"], (await elogo.FindRecipientAsync("9876543210"))!.Aliases);
        var sent = await elogo.SendAsync(Document(InvoiceProfile.Basic, "urn:mail:defaultpk@ornek.com"));
        Assert.Equal(EInvoiceStatus.Queued, sent.Status);
        Assert.Equal(2, logins);

        var send = fake.Operation(fake.Calls.Count - 1);
        Assert.Equal("E2", Value(send, "sessionID"));
        Assert.Equal(["DOCUMENTTYPE=EINVOICE", "ALIAS=urn:mail:defaultpk@ornek.com", "SIGNED=0"],
            send.Descendants().Where(e => e.Name.LocalName == "string").Select(e => e.Value));
        string data = Value(send, "Value")!;
        byte[] xml = Unzip(data, out string entry);
        Assert.Equal("3F2B8C5E-1A2B-4C3D-9E8F-0A1B2C3D4E5F.xml", entry);
        Assert.Equal("IRN2026000000001", UblId(xml));
        Assert.Equal(Convert.ToHexStringLower(MD5.HashData(Convert.FromBase64String(data))), Value(send, "hash"));
        Assert.Equal(["binaryData", "fileName", "hash"], send.Elements().Last().Elements().Select(e => e.Name.LocalName));
        Assert.Equal("https://pb-demo.elogo.com.tr/PostBoxService.svc", fake.Calls[^1].Request.RequestUri!.ToString());

        var state = await elogo.GetStatusAsync(sent.Uuid);
        Assert.Equal(EInvoiceStatus.Delivered, state!.Status);
        Assert.Equal("IRN2026000000001", state.Number);
    }

    [Fact]
    public async Task Sovos_uses_basic_auth_and_treats_numbered_faults_as_refusals()
    {
        var fake = new Fake((request, body) => request.Headers.GetValues("SOAPAction").Single() switch
        {
            "\"getUserList\"" => Soap("""<getUserListResponse xmlns="http:/fitcons.com/eInvoice/"><User><Identifier>9876543210</Identifier><Alias>urn:mail:defaultpk@ornek.com</Alias><Title>ÖRNEK TİCARET</Title><Type>OZEL</Type></User></getUserListResponse>"""),
            "\"sendUBL\"" => Soap("""<S:Fault><faultcode>s:Server</faultcode><faultstring>Fatura ID sistemde mevcut</faultstring><detail><ProcessingFault xmlns="http:/fitcons.com/eInvoice/"><Code>3012</Code><Message>Fatura ID sistemde mevcut - ID: IRN2026000000001</Message></ProcessingFault></detail></S:Fault>"""),
            "\"sendInvoice\"" => Soap("""<ns2:sendInvoiceResponseType xmlns:ns2="http://fitcons.com/earchive/invoice"><Detail>Fatura kuyruğa alındı</Detail><Result><Result>SUCCESS</Result></Result></ns2:sendInvoiceResponseType>"""),
            "\"getInvoiceStatus\"" => Soap("""<S:Fault><faultcode>s:Client</faultcode><faultstring>Fatura bulunamadı</faultstring></S:Fault>"""),
            _ => Soap("""<S:Fault><faultcode>s:Client</faultcode><faultstring>Invoice could not be found!</faultstring><detail><processingFaultType xmlns="http://fitcons.com/earchive/base"><Code xmlns="">0</Code><Text xmlns="">Invoice could not be found!</Text></processingFaultType></detail></S:Fault>""")
        });
        var sovos = new SovosEInvoiceProvider(new HttpClient(fake), Options.Create(new SovosOptions
        {
            Username = "user", Password = "pass", TaxNumber = "4840847211", SenderAlias = "urn:mail:defaultgb@ironnet.example", UseTest = true
        }));

        Assert.Equal(["urn:mail:defaultpk@ornek.com"], (await sovos.FindRecipientAsync("9876543210"))!.Aliases);
        Assert.Equal("Basic dXNlcjpwYXNz", fake.Calls[0].Request.Headers.Authorization!.ToString());
        var list = fake.Operation(0);
        Assert.Equal(XName.Get("getUserListRequest", "http:/fitcons.com/eInvoice/"), list.Name);
        Assert.Equal(["Identifier", "VKN_TCKN", "Role", "Filter_VKN_TCKN"], list.Elements().Select(e => e.Name.LocalName));

        var refused = await sovos.SendAsync(Document(InvoiceProfile.Basic, "urn:mail:defaultpk@ornek.com"));
        Assert.Equal(EInvoiceStatus.Failed, refused.Status);
        Assert.StartsWith("3012:", refused.Message);
        var ubl = fake.Operation(1);
        Assert.Equal("INVOICE", Value(ubl, "DocType"));
        Assert.Equal("IRN2026000000001", UblId(Unzip(Value(ubl, "DocData")!, out _)));

        var archived = await sovos.SendAsync(Document(InvoiceProfile.Archive));
        Assert.Equal(EInvoiceStatus.Queued, archived.Status);
        var send = fake.Operation(2);
        Assert.Equal("http://fitcons.com/earchive/invoice", send.Name.NamespaceName);
        Assert.Equal("", send.Element("senderID")!.Name.NamespaceName);
        Assert.Equal("10000000146", send.Element("receiverID")!.Value);
        Assert.Equal("https://earsivwstest.fitbulut.com/ClientEArsivServicesPort.svc", fake.Calls[2].Request.RequestUri!.ToString());

        Assert.Null(await sovos.GetStatusAsync(archived.Uuid));
    }

    [Fact]
    public void Registration_replaces_the_provider_and_validates_options()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IronNet:Services:EInvoice:Izibiz:Username"] = "u",
            ["IronNet:Services:EInvoice:Izibiz:Password"] = "p",
        }).Build();
        var services = new ServiceCollection();
        services.AddIronNetEInvoice(inMemory: true).AddIzibizEInvoice(config);
        using var sp = services.BuildServiceProvider();
        Assert.IsType<IzibizEInvoiceProvider>(sp.GetRequiredService<IEInvoiceProvider>());
        Assert.NotNull(sp.CreateScope().ServiceProvider.GetRequiredService<IEInvoiceService>());

        var broken = new ServiceCollection().AddSovosEInvoice(new ConfigurationBuilder().Build()).BuildServiceProvider();
        var error = Assert.ThrowsAny<Exception>(() => broken.GetRequiredService<IOptions<SovosOptions>>().Value);
        Assert.Contains("TaxNumber", error.Message);
    }

    [Theory]
    [InlineData(1300, "2", false, false, EInvoiceStatus.Delivered)]
    [InlineData(1220, "1", false, false, EInvoiceStatus.Sent)]
    [InlineData(1150, "-1", false, false, EInvoiceStatus.Failed)]
    [InlineData(30, "1", false, false, EInvoiceStatus.Queued)]
    [InlineData(50, "1", false, false, EInvoiceStatus.Sent)]
    [InlineData(1300, "2", true, false, EInvoiceStatus.Cancelled)]
    public void Elogo_states(int code, string status, bool cancelled, bool archive, EInvoiceStatus expected)
        => Assert.Equal(expected, (EInvoiceStatus)typeof(ElogoEInvoiceProvider).GetMethod("State",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [code, status, cancelled, archive])!);
}

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using IronNet.Shipping;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

public class ShippingTests
{
    private sealed class Fake(Func<HttpRequestMessage, string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request, body));
            var (status, text) = answer(request, body);
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, text.StartsWith('<') ? "text/xml" : "application/json") };
        }

        public XElement Operation(int call) => XDocument.Parse(Calls[call].Body).Root!.Elements().Single().Elements().Single();
    }

    private static string Soap(string inner) =>
        $"""<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body>{inner}</soap:Body></soap:Envelope>""";

    private static ShipmentRequest Order(decimal? cod = null) => new()
    {
        ReferenceKey = "SIP1042",
        InvoiceNumber = "IRN2026000000001",
        Receiver = new ShipmentReceiver
        {
            Name = "Ayşe Yılmaz", Address = "Atatürk Cad. 5 <Kat 2>", City = "İzmir", District = "Konak", Phone = "+90 (532) 111 22 33",
            Email = "ayse@example.com", TaxNumber = "10000000146"
        },
        Pieces = 2, Desi = 3, Kg = 2.5m, CashOnDelivery = cod, Description = "Kitap"
    };

    private static string? Value(XElement op, string name) => op.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    [Fact]
    public async Task Yurtici_creates_queries_and_cancels()
    {
        var fake = new Fake((_, body) => body.Contains("createShipment")
            ? (HttpStatusCode.OK, Soap("""<ns2:createShipmentResponse xmlns:ns2="http://yurticikargo.com.tr/ShippingOrderDispatcherServices"><ShippingOrderResultVO><outFlag>0</outFlag><outResult>Başarılı</outResult><shippingOrderDetailVO><cargoKey>SIP1042</cargoKey><errCode>0</errCode></shippingOrderDetailVO></ShippingOrderResultVO></ns2:createShipmentResponse>"""))
            : body.Contains("queryShipment")
                ? (HttpStatusCode.OK, Soap("""<ns2:queryShipmentResponse xmlns:ns2="http://yurticikargo.com.tr/ShippingOrderDispatcherServices"><ShippingDeliveryVO><outFlag>0</outFlag><shippingDeliveryDetailVO><operationStatus>IND</operationStatus><operationMessage>Kargo yolda</operationMessage><shippingDeliveryItemDetailVO><docId>123456789012</docId><invDocCargoVOArray><eventName>Kargo Kabul</eventName><unitName>Konak</unitName><cityName>İzmir</cityName><eventDate>20261218</eventDate><eventTime>143000</eventTime></invDocCargoVOArray><invDocCargoVOArray><eventName>Dağıtıma Çıkarıldı</eventName><eventDate>20261219</eventDate><eventTime>091500</eventTime></invDocCargoVOArray></shippingDeliveryItemDetailVO></shippingDeliveryDetailVO></ShippingDeliveryVO></ns2:queryShipmentResponse>"""))
                : (HttpStatusCode.OK, Soap("""<ns2:cancelShipmentResponse xmlns:ns2="http://yurticikargo.com.tr/ShippingOrderDispatcherServices"><ShippingOrderResultVO><outFlag>0</outFlag><shippingCancelDetailVO><operationStatus>CNL</operationStatus></shippingCancelDetailVO></ShippingOrderResultVO></ns2:cancelShipmentResponse>""")));
        var yurtici = new YurticiCargoProvider(new HttpClient(fake), Options.Create(new YurticiOptions { Username = "YKTEST", Password = "YK", UseTest = true }));

        var created = await yurtici.CreateAsync(Order(cod: 150));
        Assert.True(created.Succeeded);
        var op = fake.Operation(0);
        Assert.Equal("createShipment", op.Name.LocalName);
        Assert.Equal("http://yurticikargo.com.tr/ShippingOrderDispatcherServices", op.Name.NamespaceName);
        Assert.Equal("YKTEST", Value(op, "wsUserName"));
        Assert.NotNull(op.Element("userLanguage"));
        Assert.Equal("5321112233", Value(op, "receiverPhone1"));
        Assert.Equal("Atatürk Cad. 5 <Kat 2>", Value(op, "receiverAddress"));
        Assert.Equal("150", Value(op, "ttInvoiceAmount"));
        Assert.Equal("2.5", Value(op, "kg"));
        Assert.Equal("0", Value(op, "ttDocumentId"));
        Assert.StartsWith("https://testws.yurticikargo.com/", fake.Calls[0].Request.RequestUri!.ToString());

        var info = await yurtici.TrackAsync("SIP1042");
        Assert.NotNull(fake.Operation(1).Element("wsLanguage"));
        Assert.Equal(ShipmentStatus.OutForDelivery, info!.Status);   // IND, refined by the last event
        Assert.Equal("123456789012", info.TrackingNumber);
        Assert.Equal("https://www.yurticikargo.com/tr/online-servisler/gonderi-sorgula?code=123456789012", info.TrackingUrl);
        Assert.Equal(new DateTime(2026, 12, 18, 14, 30, 0), info.Events[0].At);
        Assert.Equal("Konak / İzmir", info.Events[0].Location);

        Assert.True(await yurtici.CancelAsync("SIP1042"));
    }

    [Fact]
    public async Task Yurtici_errors_and_faults()
    {
        var fake = new Fake((_, body) => body.Contains("createShipment")
            ? (HttpStatusCode.OK, Soap("""<r><outFlag>1</outFlag><shippingOrderDetailVO><errCode>60020</errCode><errMessage>Kargo anahtarı daha önce kullanılmış</errMessage></shippingOrderDetailVO></r>"""))
            : (HttpStatusCode.InternalServerError, Soap("""<soap:Fault><faultcode>soap:Server</faultcode><faultstring>Kullanıcı bulunamadı</faultstring></soap:Fault>""")));
        var yurtici = new YurticiCargoProvider(new HttpClient(fake), Options.Create(new YurticiOptions { Username = "u", Password = "p" }));
        var created = await yurtici.CreateAsync(Order());
        Assert.False(created.Succeeded);
        Assert.Equal("60020", created.ErrorCode);
        Assert.Contains("daha önce", created.Message);
        var fault = await Assert.ThrowsAsync<CargoProviderException>(() => yurtici.TrackAsync("X"));
        Assert.Equal("Kullanıcı bulunamadı", fault.Message);
    }

    [Fact]
    public async Task Aras_sets_order_and_queries_with_xml_strings()
    {
        var fake = new Fake((request, body) => request.Headers.GetValues("SOAPAction").Single() switch
        {
            "\"http://tempuri.org/SetOrder\"" => (HttpStatusCode.OK, Soap("""<SetOrderResponse xmlns="http://tempuri.org/"><SetOrderResult><OrderResultInfo><ResultCode>0</ResultCode><ResultMessage>Başarılı</ResultMessage></OrderResultInfo></SetOrderResult></SetOrderResponse>""")),
            "\"http://tempuri.org/IArasCargoIntegrationService/GetQueryJSON\"" => (HttpStatusCode.OK, Soap(
                """<GetQueryJSONResponse xmlns="http://tempuri.org/"><GetQueryJSONResult>{"QueryResult":{"Cargo":{"KARGO_TAKIP_NO":"1234567890123","DURUM_KODU":"3","DURUMU":"TESLİMAT ŞUBESİNDE"}}}</GetQueryJSONResult></GetQueryJSONResponse>""")),
            _ => (HttpStatusCode.OK, Soap("""<CancelDispatchResponse xmlns="http://tempuri.org/"><CancelDispatchResult><ResultCode>999</ResultCode></CancelDispatchResult></CancelDispatchResponse>"""))
        });
        var aras = new ArasCargoProvider(new HttpClient(fake), Options.Create(new ArasOptions { Username = "neodyum", Password = "nd2580", CustomerCode = "1932448851342", UseTest = true }));

        Assert.True((await aras.CreateAsync(Order(cod: 99.9m))).Succeeded);
        var op = fake.Operation(0);
        Assert.Equal(XName.Get("SetOrder", "http://tempuri.org/"), op.Name);
        Assert.Equal("SIP1042", Value(op, "IntegrationCode"));
        Assert.Equal("05321112233", Value(op, "ReceiverPhone1"));
        Assert.Equal("1", Value(op, "IsCod"));
        Assert.Equal("99.9", Value(op, "CodAmount"));
        Assert.Equal(2, op.Descendants(XName.Get("PieceDetail", "http://tempuri.org/")).Count());
        Assert.Equal("neodyum", op.Element(XName.Get("userName", "http://tempuri.org/"))!.Value);

        var info = await aras.TrackAsync("SIP1042");
        Assert.Equal(ShipmentStatus.AtDeliveryBranch, info!.Status);
        Assert.Equal("1234567890123", info.TrackingNumber);
        var login = XElement.Parse(Value(fake.Operation(1), "loginInfo")!);
        Assert.Equal("1932448851342", login.Element("CustomerCode")!.Value);
        Assert.Contains("ArasCargoIntegrationService.svc", fake.Calls[1].Request.RequestUri!.ToString());

        Assert.False(await aras.CancelAsync("SIP1042"));   // 999: the waybill is issued
    }

    [Fact]
    public async Task Mng_logs_in_once_creates_and_tracks()
    {
        MngCargoProviderReset();
        var fake = new Fake((request, body) => request.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/token") => (HttpStatusCode.OK, """{"jwt":"jwt-1","jwtExpireDate":"2026-12-20T20:00:00"}"""),
            var p when p.EndsWith("/createOrder") => (HttpStatusCode.OK, """[{"orderInvoiceId":"1","referenceId":"SIP1042"}]"""),
            var p when p.EndsWith("/createbarcode") => (HttpStatusCode.OK, """[{"shipmentId":"700000000001","barcodes":[{"barcode":"SIP1042_1","value":"^XA…^XZ"}]}]"""),
            var p when p.Contains("/getshipmentstatus/") => (HttpStatusCode.OK, """[{"shipmentId":"700000000001","shipmentStatusCode":4,"shipmentStatus":"Dağıtımda","trackingUrl":"https://kargotakip.mngkargo.com.tr/?takipNo=700000000001"}]"""),
            var p when p.Contains("/trackshipment/") => (HttpStatusCode.OK, """[{"eventStatus":"Kabul","eventDateTime2":"2026-12-18T10:00:00"},{"eventStatus":"Dağıtımda","eventDateTime2":"2026-12-19T09:00:00"}]"""),
            _ => (HttpStatusCode.BadRequest, """{"error":{"code":"20001","message":"VARIŞ ŞUBESİ BULUNAMADI"}}""")
        });
        var mng = new MngCargoProvider(new HttpClient(fake), Options.Create(new MngOptions { ClientId = "id", ClientSecret = "secret", CustomerNumber = "123", Password = "pw", UseTest = true }));

        var created = await mng.CreateAsync(Order());
        Assert.True(created.Succeeded);
        Assert.Equal("700000000001", created.TrackingNumber);
        Assert.Equal("^XA…^XZ", created.Label);
        var order = JsonNode.Parse(fake.Calls[1].Body)!;
        Assert.Equal("SIP1042", order["order"]!["referenceId"]!.GetValue<string>());
        Assert.Equal("5321112233", order["recipient"]!["mobilePhoneNumber"]!.GetValue<string>());
        Assert.Equal("Bearer jwt-1", fake.Calls[1].Request.Headers.Authorization!.ToString());
        Assert.Equal("id", fake.Calls[1].Request.Headers.GetValues("X-IBM-Client-Id").Single());

        var info = await mng.TrackAsync("sip1042");
        Assert.Equal(ShipmentStatus.OutForDelivery, info!.Status);
        Assert.Equal(2, info.Events.Count);
        Assert.Single(fake.Calls, c => c.Request.RequestUri!.AbsolutePath.EndsWith("/token"));
        Assert.Contains("/getshipmentstatus/SIP1042", fake.Calls.Select(c => c.Request.RequestUri!.AbsolutePath).Last(p => p.Contains("status")));

        Assert.False(await mng.CancelAsync("SIP1042"));     // the fake answers 400 with an error code
    }

    private static void MngCargoProviderReset() => typeof(MngCargoProvider).GetMethod("ResetToken", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null);

    [Fact]
    public async Task Surat_creates_and_reads_the_dataset_row()
    {
        var fake = new Fake((request, _) => request.Headers.GetValues("SOAPAction").Single().Contains("GonderiyiKargoyaGonder")
            ? (HttpStatusCode.OK, Soap("""<GonderiyiKargoyaGonderYeniSiparisBarkodOlusturResponse xmlns="http://tempuri.org/"><GonderiyiKargoyaGonderYeniSiparisBarkodOlusturResult><isError>false</isError><Message>Tamam</Message><Barcode>SRT123</Barcode></GonderiyiKargoyaGonderYeniSiparisBarkodOlusturResult></GonderiyiKargoyaGonderYeniSiparisBarkodOlusturResponse>"""))
            : (HttpStatusCode.OK, Soap("""<WebSiparisKoduResponse xmlns="http://tempuri.org/"><WebSiparisKoduResult><diffgr:diffgram xmlns:msdata="urn:schemas-microsoft-com:xml-msdata" xmlns:diffgr="urn:schemas-microsoft-com:xml-diffgram-v1"><NewDataSet xmlns=""><Table diffgr:id="Table1"><TakipNo>12345678901234</TakipNo><Durum>TESLİM EDİLDİ</Durum><TeslimAlan>AYŞE</TeslimAlan></Table></NewDataSet></diffgr:diffgram></WebSiparisKoduResult></WebSiparisKoduResponse>""")));
        var surat = new SuratCargoProvider(new HttpClient(fake), Options.Create(new SuratOptions { CustomerCode = "1038106246", Password = "123456", WebPassword = "123456.Ff" }));

        var created = await surat.CreateAsync(Order(cod: 10));
        Assert.True(created.Succeeded);
        var op = fake.Operation(0);
        Assert.Equal("1038106246", Value(op, "KullaniciAdi"));
        Assert.Equal("SIP1042", Value(op, "OzelKargoTakipNo"));
        Assert.Equal("1", Value(op, "KapidanOdemeTahsilatTipi"));

        var info = await surat.TrackAsync("SIP1042");
        Assert.Equal(ShipmentStatus.Delivered, info!.Status);
        Assert.Equal("https://www.suratkargo.com.tr/KargoTakip/?kargotakipno=12345678901234", info.TrackingUrl);
        Assert.Equal("123456.Ff", Value(fake.Operation(1), "Sifre"));
    }

    [Fact]
    public async Task In_memory_provider_and_registry()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        services.AddIronNetShipping().AddInMemory();
        using var sp = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var provider = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ICargoProviders>(sp).Get("memory");
        Assert.True((await provider.CreateAsync(Order())).Succeeded);
        Assert.False((await provider.CreateAsync(Order())).Succeeded);
        Assert.True(await provider.CancelAsync("SIP1042"));
        Assert.Equal(ShipmentStatus.Cancelled, (await provider.TrackAsync("SIP1042"))!.Status);
    }

    [Theory]
    [InlineData("Kargonuz teslim edildi", ShipmentStatus.Delivered)]
    [InlineData("TESLİM EDİLEMEDİ - ADRESTE YOK", ShipmentStatus.NotDelivered)]
    [InlineData("Dağıtıma çıktı", ShipmentStatus.OutForDelivery)]
    [InlineData("İade sürecinde", ShipmentStatus.Returning)]
    [InlineData("Transfer merkezinde", ShipmentStatus.InTransit)]
    public void Turkish_status_texts(string text, ShipmentStatus expected)
        => Assert.Equal(expected, (ShipmentStatus)typeof(ShipmentStatus).Assembly.GetType("IronNet.Shipping.CargoText")!
            .GetMethod("FromText")!.Invoke(null, [text])!);
}

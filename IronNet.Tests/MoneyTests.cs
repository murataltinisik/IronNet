using System.Globalization;
using System.Net;
using System.Text.Json;
using IronNet.Core.Money;
using IronNet.Turkiye;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using IronNet.Testing;
using Xunit;

namespace IronNet.Tests;

public class MoneyTests
{
    [Fact]
    public void Arithmetic_keeps_the_currency()
    {
        var price = new Money(100.10m, "try");
        Assert.Equal("TRY", price.Currency);
        Assert.Equal(Money.Try(150.15m), price + Money.Try(50.05m));
        Assert.Equal(Money.Try(-100.10m), -price);
        Assert.Equal(Money.Try(300.30m), price * 3);
        Assert.Equal(Money.Try(20.02m), price.Percent(20));
        Assert.True(price > Money.Try(100));
        Assert.Throws<CurrencyMismatchException>(() => price + new Money(1, "USD"));
        Assert.Throws<CurrencyMismatchException>(() => price < new Money(1, "USD"));
        Assert.Equal(price, default(Money) + price);   // an uninitialised zero mixes with anything
        Assert.Throws<ArgumentException>(() => new Money(1, "TL"));
        Assert.Equal(Money.Try(6), Money.Sum([Money.Try(1), Money.Try(2), Money.Try(3)], "TRY"));
    }

    [Fact]
    public void Rounding_follows_the_minor_unit()
    {
        Assert.Equal(10.13m, Money.Try(10.125m).Round().Amount);
        Assert.Equal(10.12m, Money.Try(10.125m).Round(MidpointRounding.ToEven).Amount);
        Assert.Equal(1235m, new Money(1234.5m, "JPY").Round().Amount);
        Assert.Equal(1.235m, new Money(1.2345m, "KWD").Round().Amount);
        Assert.Equal("1234.50 TRY", Money.Try(1234.5m).ToString());
        Assert.Equal("1.234,50 TRY", Money.Try(1234.5m).ToString(null, CultureInfo.GetCultureInfo("tr-TR")));
    }

    [Fact]
    public void Allocation_never_loses_a_kurus()
    {
        var parts = Money.Try(100).Split(3);
        Assert.Equal([33.34m, 33.33m, 33.33m], parts.Select(p => p.Amount));

        var shares = Money.Try(10).Allocate(70, 20, 10, 0);
        Assert.Equal([7m, 2m, 1m, 0m], shares.Select(p => p.Amount));

        var odd = Money.Try(0.05m).Allocate(1, 1);
        Assert.Equal(0.05m, odd.Sum(p => p.Amount));

        var negative = Money.Try(-100).Split(3);
        Assert.Equal(-100m, negative.Sum(p => p.Amount));
        Assert.Throws<ArgumentException>(() => Money.Try(1).Allocate(0, 0));
    }

    [Fact]
    public void Json_round_trip()
    {
        string json = JsonSerializer.Serialize(Money.Try(12.5m), JsonSerializerOptions.Web);
        Assert.Equal("""{"amount":12.5,"currency":"TRY"}""", json);
        Assert.Equal(Money.Try(12.5m), JsonSerializer.Deserialize<Money>(json, JsonSerializerOptions.Web));
    }

    private sealed class Product
    {
        public int Id { get; set; }
        public Money Price { get; set; }
    }

    private sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
    {
        public DbSet<Product> Products => Set<Product>();
        protected override void OnModelCreating(ModelBuilder b) => b.Entity<Product>().ComplexProperty(p => p.Price);
    }

    [Fact]
    public async Task Stored_as_a_complex_property()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ShopContext>().UseSqlite(connection).Options;
        await using (var db = new ShopContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Products.Add(new Product { Price = new Money(99.90m, "EUR") });
            await db.SaveChangesAsync();
        }
        await using (var db = new ShopContext(options))
        {
            var product = await db.Products.SingleAsync(p => p.Price.Currency == "EUR");
            Assert.Equal(new Money(99.90m, "EUR"), product.Price);
        }
    }

    private const string Bulletin = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Tarih_Date Tarih="16.12.2026" Date="12/16/2026" Bulten_No="2026/240">
          <Currency CrossOrder="0" Kod="USD" CurrencyCode="USD">
            <Unit>1</Unit><Isim>ABD DOLARI</Isim><CurrencyName>US DOLLAR</CurrencyName>
            <ForexBuying>40.0000</ForexBuying><ForexSelling>40.1000</ForexSelling>
            <BanknoteBuying>39.9000</BanknoteBuying><BanknoteSelling>40.2000</BanknoteSelling>
          </Currency>
          <Currency CrossOrder="2" Kod="EUR" CurrencyCode="EUR">
            <Unit>1</Unit><ForexBuying>44.0000</ForexBuying><ForexSelling>44.1000</ForexSelling>
            <BanknoteBuying></BanknoteBuying><BanknoteSelling></BanknoteSelling>
          </Currency>
          <Currency CrossOrder="13" Kod="JPY" CurrencyCode="JPY">
            <Unit>100</Unit><ForexBuying>26.0000</ForexBuying><ForexSelling>26.2000</ForexSelling>
          </Currency>
          <Currency CrossOrder="19" Kod="XDR" CurrencyCode="XDR">
            <Unit>1</Unit><ForexBuying>54.1</ForexBuying><ForexSelling></ForexSelling>
          </Currency>
        </Tarih_Date>
        """;

    private sealed class FakeTcmb(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<string> Paths = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            lock (Paths) Paths.Add(path);
            return Task.FromResult(answer(path));
        }
    }

    private static HttpResponseMessage Xml(string xml) => new(HttpStatusCode.OK) { Content = new StringContent(xml) };

    private static (TcmbExchangeRateProvider Provider, FakeTcmb Http, TestClock Clock) Tcmb(Func<string, HttpResponseMessage> answer)
    {
        var http = new FakeTcmb(answer);
        var services = new ServiceCollection();
        services.AddHttpClient(TcmbExchangeRateProvider.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => http);
        var factory = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
        // 18 Dec 2026, 12:00 in Istanbul (a Friday).
        var clock = new TestClock(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        var provider = new TcmbExchangeRateProvider(factory, Options.Create(new TcmbOptions()),
            NullLogger<TcmbExchangeRateProvider>.Instance, clock);
        return (provider, http, clock);
    }

    [Fact]
    public void Parses_a_TCMB_bulletin()
    {
        var table = TcmbExchangeRateProvider.Parse(System.Xml.Linq.XDocument.Parse(Bulletin), TcmbRateType.ForexBuying);
        Assert.Equal(new DateOnly(2026, 12, 16), table.Date);
        Assert.Equal(40m, table.Rates["USD"]);
        Assert.Equal(0.26m, table.Rates["JPY"]);       // quoted per 100 yen
        Assert.Equal(1m, table.Rates["TRY"]);
        Assert.Equal(1.1m, table.Rate("EUR", "USD"));
        Assert.Null(table.Rate("USD", "GBP"));

        var banknotes = TcmbExchangeRateProvider.Parse(System.Xml.Linq.XDocument.Parse(Bulletin), TcmbRateType.BanknoteSelling);
        Assert.False(banknotes.Rates.ContainsKey("EUR"));  // empty values are skipped
        Assert.Equal(40.2m, banknotes.Rates["USD"]);
    }

    [Fact]
    public async Task Steps_back_over_days_without_a_bulletin_and_caches_them()
    {
        var (provider, http, _) = Tcmb(path => path.EndsWith("/202612/16122026.xml")
            ? Xml(Bulletin)
            : new HttpResponseMessage(HttpStatusCode.NotFound));

        var table = await provider.GetRatesAsync(new DateOnly(2026, 12, 17));   // no bulletin on the 17th (say, a holiday)
        Assert.Equal(new DateOnly(2026, 12, 16), table!.Date);
        Assert.Equal(["/kurlar/202612/17122026.xml", "/kurlar/202612/16122026.xml"], http.Paths);

        await provider.GetRatesAsync(new DateOnly(2026, 12, 17));
        Assert.Equal(2, http.Paths.Count);   // both days answered from the cache
    }

    [Fact]
    public async Task Latest_comes_from_today_xml_and_is_cached_for_a_while()
    {
        var (provider, http, clock) = Tcmb(path => path.EndsWith("/today.xml") ? Xml(Bulletin) : new HttpResponseMessage(HttpStatusCode.NotFound));
        var rates = new ExchangeRates(provider);

        Assert.Equal(new Money(25m, "USD"), await rates.ConvertAsync(Money.Try(1000), "USD"));
        Assert.Equal(Money.Try(440m), await rates.ConvertAsync(new Money(10, "EUR"), "TRY"));
        Assert.Single(http.Paths);

        clock.Advance(TimeSpan.FromMinutes(16));
        await rates.GetRateAsync("USD", "TRY");
        Assert.Equal(2, http.Paths.Count);

        var missing = await Assert.ThrowsAsync<ExchangeRateUnavailableException>(() => rates.GetRateAsync("USD", "GBP"));
        Assert.Equal(503, missing.StatusCode);
        Assert.Equal(1m, await rates.GetRateAsync("TRY", "try"));
    }

    [Fact]
    public async Task A_failing_site_is_not_remembered_as_a_holiday()
    {
        bool down = true;
        var (provider, http, _) = Tcmb(_ => down ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Xml(Bulletin));

        Assert.Null(await provider.GetRatesAsync(new DateOnly(2026, 12, 16)));
        down = false;
        Assert.Equal(new DateOnly(2026, 12, 16), (await provider.GetRatesAsync(new DateOnly(2026, 12, 16)))!.Date);
    }

    [Fact]
    public void Registration()
    {
        var sp = new ServiceCollection().AddLogging().AddIronNetTcmbExchangeRates().BuildServiceProvider();
        Assert.IsType<TcmbExchangeRateProvider>(sp.GetRequiredService<IExchangeRateProvider>());
        Assert.IsType<ExchangeRates>(sp.GetRequiredService<IExchangeRates>());
    }
}

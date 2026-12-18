using System.Net;
using System.Text;
using System.Text.Json;
using IronNet.Core.Entity;
using IronNet.Core.Search;
using IronNet.Search;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests.Searching;

[SearchIndex("products")]
public class Product : Entity<Guid>
{
    [Searchable(3)] public string Name { get; set; } = "";
    [Searchable] public string Description { get; set; } = "";
    [SearchFilter] public string Category { get; set; } = "";
    [SearchStored] public decimal Price { get; set; }
    public string InternalNote { get; set; } = "";
}

public class SearchContext(DbContextOptions<SearchContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>().Ignore(p => p.DomainEvents);
        modelBuilder.Entity<Product>().HasQueryFilter(p => !p.IsDeleted);
    }
}

public class SearchTests
{
    private static InMemorySearchIndex<Product> Memory() => new(Options.Create(new SearchOptions()));

    private static Product P(string name, string description = "", string category = "tools", decimal price = 1)
        => new() { Id = Guid.NewGuid(), Name = name, Description = description, Category = category, Price = price, InternalNote = "secret" };

    [Fact]
    public async Task Words_match_with_weights_prefixes_and_turkish_folding()
    {
        var index = Memory();
        var drill = P("Darbeli Matkap", "Beton için güçlü");
        var bits = P("Matkap Ucu Seti", "Darbeli matkaplar için");
        var lamp = P("Çalışma Lambası", "Işıklı, şarjlı", "lighting");
        await index.IndexAsync([drill, bits, lamp]);

        var result = await index.SearchAsync(new SearchQuery("darbeli matk"));
        Assert.Equal(2, result.Total);
        Assert.Equal(drill.Id.ToString(), result.Hits[0].Id); // "Darbeli" in the name outranks the description
        Assert.Equal("", result.Hits[0].Document.InternalNote);
        Assert.Equal(1, result.Hits[0].Document.Price);

        Assert.Equal(lamp.Id.ToString(), Assert.Single((await index.SearchAsync(new SearchQuery("CALISMA isikli"))).Hits).Id);
        Assert.Empty((await index.SearchAsync(new SearchQuery("matk beton"))).Hits); // only the last word is a prefix
        Assert.Single((await index.SearchAsync(new SearchQuery("beton matk"))).Hits);
    }

    [Fact]
    public async Task Filters_paging_updates_and_removal()
    {
        var index = Memory();
        var items = Enumerable.Range(0, 25).Select(i => P($"Vida {i}", category: i % 2 == 0 ? "even" : "odd")).ToList();
        await index.IndexAsync(items);

        var odd = await index.SearchAsync(new SearchQuery("vida", Page: 1, Size: 5, Filters: new Dictionary<string, string> { ["category"] = "odd" }));
        Assert.Equal((12, 5), (odd.Total, odd.Hits.Count));
        Assert.All(odd.Hits, h => Assert.Equal("odd", h.Document.Category));
        Assert.Equal(25, (await index.SearchAsync(new SearchQuery(null, Size: 1000))).Total);
        await Assert.ThrowsAsync<ArgumentException>(() => index.SearchAsync(new SearchQuery("x", Filters: new Dictionary<string, string> { ["Name"] = "x" })));

        items[0].Name = "Somun";
        await index.IndexAsync([items[0]]);
        await index.RemoveAsync([items[1].Id.ToString()]);
        Assert.Equal(23, (await index.SearchAsync(new SearchQuery("vida"))).Total);
        Assert.Single((await index.SearchAsync(new SearchQuery("somun"))).Hits);
    }

    [Fact]
    public async Task Saved_entities_follow_into_the_index()
    {
        await using var db = new SqliteConnection("DataSource=:memory:");
        await db.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIronNetSearch(new ConfigurationBuilder().Build()).Sync<Product>();
        services.AddDbContext<SearchContext>((sp, o) => o.UseSqlite(db).UseIronNetSearch(sp));
        await using var provider = services.BuildServiceProvider();
        var index = provider.GetRequiredService<ISearchIndex<Product>>();

        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SearchContext>();
        await context.Database.EnsureCreatedAsync();
        var hammer = P("Çekiç");
        var saw = P("Testere");
        context.AddRange(hammer, saw);
        await context.SaveChangesAsync();
        Assert.Equal(2, (await index.SearchAsync(new SearchQuery(null))).Total);

        hammer.Name = "Lastik Çekiç";
        saw.IsDeleted = true;
        await context.SaveChangesAsync();
        Assert.Single((await index.SearchAsync(new SearchQuery("lastik"))).Hits);
        Assert.Empty((await index.SearchAsync(new SearchQuery("testere"))).Hits);

        context.Remove(hammer);
        await context.SaveChangesAsync();
        Assert.Equal(0, (await index.SearchAsync(new SearchQuery(null))).Total);

        await index.ReindexAsync(context.Products.IgnoreQueryFilters().Where(p => !p.IsDeleted).AsAsyncEnumerable());
        Assert.Equal(0, (await index.SearchAsync(new SearchQuery(null))).Total);
    }

    private sealed class FakeMeili : HttpMessageHandler
    {
        public readonly List<(string Method, string Path, string Body, string? Auth)> Calls = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request.Method.Method, request.RequestUri!.PathAndQuery, body, request.Headers.Authorization?.ToString()));
            var json = request.RequestUri.AbsolutePath.EndsWith("/search")
                ? """{"hits":[{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","name":"Matkap","category":"tools","price":12.5,"_rankingScore":0.9}],"estimatedTotalHits":41}"""
                : """{"taskUid":1}""";
            return new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task Meilisearch_gets_settings_documents_filters_and_deletions()
    {
        var fake = new FakeMeili();
        var options = Options.Create(new SearchOptions { Provider = SearchProvider.Meilisearch, Url = "http://meili.test:7700", ApiKey = "k", IndexPrefix = "test_" });
        var index = new MeilisearchIndex<Product>(new HttpClient(fake), options);

        var product = P("Matkap", "Darbeli", price: 12.5m);
        await index.IndexAsync([product]);
        var result = await index.SearchAsync(new SearchQuery("matk", Page: 2, Size: 10, Filters: new Dictionary<string, string> { ["category"] = "to\"ols" }));
        await index.RemoveAsync([product.Id.ToString()]);

        Assert.Equal(("PATCH", "/indexes/test_products/settings"), (fake.Calls[0].Method, fake.Calls[0].Path));
        using (var settings = JsonDocument.Parse(fake.Calls[0].Body))
        {
            Assert.Equal(["name", "description"], settings.RootElement.GetProperty("searchableAttributes").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal(["category"], settings.RootElement.GetProperty("filterableAttributes").EnumerateArray().Select(e => e.GetString()));
        }
        Assert.Equal("/indexes/test_products/documents?primaryKey=id", fake.Calls[1].Path);
        Assert.DoesNotContain("secret", fake.Calls[1].Body);
        Assert.Contains("\"price\":12.5", fake.Calls[1].Body);
        Assert.All(fake.Calls, c => Assert.Equal("Bearer k", c.Auth));

        using (var search = JsonDocument.Parse(fake.Calls[2].Body))
        {
            Assert.Equal(20, search.RootElement.GetProperty("offset").GetInt32());
            Assert.Equal("category = \"to\\\"ols\"", search.RootElement.GetProperty("filter")[0].GetString());
        }
        Assert.Equal(41, result.Total);
        var hit = Assert.Single(result.Hits);
        Assert.Equal(("7c9e6679-7425-40de-944b-e07fc1f90ae7", "Matkap", 12.5m, 0.9), (hit.Id, hit.Document.Name, hit.Document.Price, hit.Score));
        Assert.Equal(("POST", "/indexes/test_products/documents/delete-batch"), (fake.Calls[3].Method, fake.Calls[3].Path));
        Assert.Equal(4, fake.Calls.Count); // settings are sent once
    }

    [Fact]
    public void Options_are_validated()
    {
        Assert.Contains(new SearchOptions { Provider = SearchProvider.Meilisearch }.Validate(), e => e.StartsWith("Url"));
        Assert.Contains(new SearchOptions { IndexPrefix = "a b" }.Validate(), e => e.StartsWith("IndexPrefix"));
        Assert.Empty(new SearchOptions().Validate());
    }
}

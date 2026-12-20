using IronNet.Core.Querying;
using IronNet.Data.Conventions;
using IronNet.Data.Outbox;
using IronNet.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Tests;

public class SqlOrder
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public decimal Total { get; set; }
    public OrderState State { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SqlContext(DbContextOptions<SqlContext> options) : DbContext(options)
{
    public DbSet<SqlOrder> Orders => Set<SqlOrder>();
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SqlOrder>().Property(o => o.Total).HasConversion<double>();
        modelBuilder.ApplyIronNetOutbox().ApplyIronNetConventions();
    }
}

/// <summary>Runs the generated expressions against SQLite, so they must translate to SQL.</summary>
public sealed class SqlTranslationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly SqlContext _context;

    public SqlTranslationTests()
    {
        _connection.Open();
        _context = new SqlContext(new DbContextOptionsBuilder<SqlContext>().UseSqlite(_connection).UseIronNet().Options);
        _context.Database.EnsureCreated();
        _context.Orders.AddRange(
            new SqlOrder { Code = "A-1", Total = 50, State = OrderState.Open, CreatedAt = new DateTime(2026, 1, 1) },
            new SqlOrder { Code = "A-2", Total = 150, State = OrderState.Paid, CreatedAt = new DateTime(2026, 2, 1) },
            new SqlOrder { Code = "B-1", Total = 300, State = OrderState.Closed, CreatedAt = new DateTime(2026, 3, 1) });
        _context.SaveChanges();
    }

    private static readonly QueryFields<SqlOrder> Fields = new QueryFields<SqlOrder>()
        .Field("code", o => o.Code).Field("total", o => o.Total).Field("state", o => o.State).Field("createdAt", o => o.CreatedAt);

    [Fact]
    public async Task A_scoped_filter_translates_to_sql()
    {
        var codes = await _context.Orders.Where(Fields.Filter("code startswith 'A' or total gt 0", o => o.State != OrderState.Closed))
            .OrderBy(o => o.Code).Select(o => o.Code).ToArrayAsync();
        Assert.Equal(["A-1", "A-2"], codes);
    }

    [Theory]
    [InlineData("code gt 'A-2' or (state in ('Open', 'Paid') and code contains '-1')", "code", "A-1,B-1")]
    [InlineData("createdAt ge '2026-02-01' and not (code startswith 'B')", "-code", "A-2")]
    [InlineData("total le 150", "-total", "A-2,A-1")]
    public async Task Filters_translate_to_sql(string filter, string sort, string expected)
    {
        var query = Fields.Sort(sort)!(_context.Orders.Where(Fields.Filter(filter)!));
        Assert.Contains("@", query.ToQueryString()); // values are SQL parameters
        Assert.Equal(expected.Split(','), await query.Select(o => o.Code).ToArrayAsync());
    }

    [Fact]
    public async Task Outbox_claim_and_bulk_operations_run_as_sql()
    {
        var product = new Product { Id = Guid.NewGuid(), Name = "x" };
        product.AddDomainEvent(new ProductRenamed(product.Id, "x"));
        _context.Add(product);
        await _context.SaveChangesAsync();

        var publisher = new OutboxTests_Publisher();
        var processor = new OutboxProcessor<SqlContext>(_context, publisher,
            Microsoft.Extensions.Options.Options.Create(new OutboxOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<OutboxProcessor<SqlContext>>.Instance);
        Assert.Equal(1, await processor.ProcessAsync());
        Assert.Single(publisher.Published);

        var repository = new AsyncRepository<SqlContext, Product, Guid>(_context);
        Assert.Equal(1, await repository.BulkSoftDeleteAsync(p => p.Name == "x"));
        _context.ChangeTracker.Clear();
        Assert.Equal(0, await repository.CountAsync());
        Assert.Equal(1, await repository.BulkDeleteAsync(p => p.Name == "x"));
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }
}

public sealed class OutboxTests_Publisher : MediatR.IPublisher
{
    public List<object> Published { get; } = [];
    public Task Publish(object notification, CancellationToken cancellationToken = default) { Published.Add(notification); return Task.CompletedTask; }
    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : MediatR.INotification
        => Publish((object)notification!, cancellationToken);
}

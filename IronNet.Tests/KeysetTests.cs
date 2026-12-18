using IronNet.Core.Entity;
using IronNet.Core.Exceptions;
using IronNet.Core.Pagination;
using IronNet.Core.Querying;
using IronNet.Data.Conventions;
using IronNet.Data.Pagination;
using IronNet.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Tests;

public enum Tier { Bronze, Silver, Gold }

public class Ticket : Entity<Guid>
{
    public string Code { get; set; } = string.Empty;
    public int Rank { get; set; }
    public Tier Tier { get; set; }
    public double Score { get; set; }
    public DateTime? ClosedAt { get; set; }
}

public class TicketContext(DbContextOptions<TicketContext> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetConventions();
}

public class KeysetTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private TicketContext _context = null!;
    private List<Ticket> _all = [];

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _context = new TicketContext(new DbContextOptionsBuilder<TicketContext>().UseSqlite(_connection).UseIronNet().Options);
        await _context.Database.EnsureCreatedAsync();

        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // Duplicate ranks, tiers and timestamps so the tie-breaker matters.
        _all = Enumerable.Range(0, 37).Select(i => new Ticket
        {
            Id = Guid.NewGuid(), Code = $"T{i % 9:00}-{i:00}", Rank = i % 5, Tier = (Tier)(i % 3), Score = i % 4 * 0.5,
            CreatedAt = start.AddMinutes(i / 3)
        }).ToList();
        _context.Tickets.AddRange(_all);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static async Task<List<T>> All<T>(Func<string?, Task<CursorPage<T>>> page)
    {
        var items = new List<T>();
        string? cursor = null;
        int pages = 0;
        do
        {
            var p = await page(cursor);
            items.AddRange(p.Items);
            cursor = p.NextCursor;
            Assert.True(++pages < 100);
        } while (cursor is not null);
        return items;
    }

    [Fact]
    public async Task Walking_the_cursor_returns_every_row_once_in_order()
    {
        var order = new KeysetOrder<Ticket>().Ascending(t => t.Rank).Descending(t => t.Tier).Ascending(t => t.Score).Descending(t => t.Code).Ascending(t => t.Id);
        var walked = await All(c => _context.Tickets.ToCursorPageAsync(order, c, 4));

        var expected = _all.OrderBy(t => t.Rank).ThenByDescending(t => t.Tier).ThenBy(t => t.Score)
            .ThenByDescending(t => t.Code, StringComparer.Ordinal).ThenBy(t => t.Id).Select(t => t.Id);
        Assert.Equal(expected, walked.Select(t => t.Id));
    }

    [Fact]
    public async Task Repository_default_order_and_projection()
    {
        var repository = new AsyncRepository<TicketContext, Ticket, Guid>(_context);
        var codes = await All(c => repository.CursorPaginateAsync(c, 5, t => t.Code, predicate: t => t.Rank != 0));

        // The database's Guid order is its own (text in SQLite): compare as sets per timestamp.
        var expected = _all.Where(t => t.Rank != 0).OrderByDescending(t => t.CreatedAt).ToList();
        Assert.Equal(expected.Count, codes.Count);
        Assert.Equal(expected.Select(t => t.CreatedAt).Distinct(), (await All(c => repository.CursorPaginateAsync(c, 5, predicate: t => t.Rank != 0)))
            .Select(t => t.CreatedAt).Distinct());
        Assert.Equal(expected.Select(t => t.Code).Order(), codes.Order());

        var first = await repository.CursorPaginateAsync(null, 50);
        Assert.Equal(37, first.Items.Count);
        Assert.False(first.HasMore);
    }

    [Fact]
    public async Task Rows_inserted_meanwhile_do_not_shift_the_pages()
    {
        var order = new KeysetOrder<Ticket>().Ascending(t => t.Code).Ascending(t => t.Id);
        var page1 = await _context.Tickets.ToCursorPageAsync(order, null, 10);

        _context.Tickets.Add(new Ticket { Id = Guid.NewGuid(), Code = "A-first", CreatedAt = DateTime.UtcNow });
        await _context.SaveChangesAsync();

        var page2 = await _context.Tickets.ToCursorPageAsync(order, page1.NextCursor, 10);
        var expected = _all.OrderBy(t => t.Code, StringComparer.Ordinal).ThenBy(t => t.Id).Skip(10).Take(10).Select(t => t.Code);
        Assert.Equal(expected, page2.Items.Select(t => t.Code));
    }

    [Fact]
    public async Task Tampered_or_foreign_cursors_are_refused()
    {
        var byCode = new KeysetOrder<Ticket>().Ascending(t => t.Code).Ascending(t => t.Id);
        var byRank = new KeysetOrder<Ticket>().Ascending(t => t.Rank).Ascending(t => t.Id);
        string cursor = (await _context.Tickets.ToCursorPageAsync(byCode, null, 3)).NextCursor!;

        // The same keys written with another parameter name are the same order.
        var same = new KeysetOrder<Ticket>().Ascending(x => x.Code).Ascending(x => x.Id);
        Assert.Equal(3, (await _context.Tickets.ToCursorPageAsync(same, cursor, 3)).Items.Count);

        await Assert.ThrowsAsync<InvalidPaginationException>(() => _context.Tickets.ToCursorPageAsync(byRank, cursor, 3));
        await Assert.ThrowsAsync<InvalidPaginationException>(() => _context.Tickets.ToCursorPageAsync(byCode, "not-a-cursor!", 3));
        await Assert.ThrowsAsync<InvalidPaginationException>(() => _context.Tickets.ToCursorPageAsync(byCode, cursor[..^4], 3));
    }

    [Fact]
    public void Query_fields_build_keyset_orders_and_reject_nullable_keys()
    {
        var fields = new QueryFields<Ticket>().Field("code", t => t.Code).Field("rank", t => t.Rank).Field("closedAt", t => t.ClosedAt);
        Assert.Equal(3, fields.Keyset("-rank,code", t => t.Id).Count);
        Assert.Equal(1, fields.Keyset(null, t => t.Id).Count);
        Assert.Throws<InvalidFilterException>(() => fields.Keyset("closedAt", t => t.Id));
        Assert.Throws<InvalidFilterException>(() => fields.Keyset("secret", t => t.Id));
        Assert.Throws<ArgumentException>(() => new KeysetOrder<Ticket>().Ascending(t => t.ClosedAt));
    }

    private sealed class TicketsQuery : CursorPaginatedRequest, MediatR.IRequest<int>;

    [Fact]
    public async Task The_pagination_guard_checks_cursor_page_sizes()
    {
        var guard = new IronNet.Behaviors.PaginationGuardBehavior<TicketsQuery, int>(new IronNet.Testing.TestLocalization());
        Assert.Equal(1, await guard.Handle(new TicketsQuery { Size = 20 }, _ => Task.FromResult(1), default));
        await Assert.ThrowsAsync<InvalidPaginationException>(() => guard.Handle(new TicketsQuery { Size = 0 }, _ => Task.FromResult(1), default));
        await Assert.ThrowsAsync<PageSizeExceededException>(() => guard.Handle(new TicketsQuery { Size = 10_000 }, _ => Task.FromResult(1), default));
    }
}

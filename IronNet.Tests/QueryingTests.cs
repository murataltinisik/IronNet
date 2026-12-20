using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Querying;
using IronNet.Core.Specifications;
using IronNet.Data.Conventions;
using IronNet.Data.Repositories;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Tests;

public enum OrderState { Open, Paid, Closed }

public class Customer { public string Name { get; set; } = ""; }

public class Order
{
    [Filterable, Sortable] public string Code { get; set; } = "";
    [Filterable, Sortable] public decimal Total { get; set; }
    [Filterable] public OrderState State { get; set; }
    [Filterable, Sortable] public DateTime CreatedAt { get; set; }
    [Filterable] public Guid? OwnerId { get; set; }
    public string Secret { get; set; } = "";
    public Customer Customer { get; set; } = new();
}

public class QueryFieldsTests
{
    private static readonly QueryFields<Order> Fields = QueryFields<Order>.FromAttributes()
        .Field("customer", x => x.Customer.Name, sort: false);

    private static readonly Guid Owner = Guid.NewGuid();

    private static readonly List<Order> Orders =
    [
        new() { Code = "A-1", Total = 50, State = OrderState.Open, CreatedAt = new DateTime(2026, 1, 1), Customer = new() { Name = "Acme Ltd" } },
        new() { Code = "A-2", Total = 150, State = OrderState.Paid, CreatedAt = new DateTime(2026, 2, 1), OwnerId = Owner, Customer = new() { Name = "Bolt" } },
        new() { Code = "B-1", Total = 300, State = OrderState.Closed, CreatedAt = new DateTime(2026, 3, 1), Customer = new() { Name = "O'Brien Ltd" } },
    ];

    private static string[] Run(string? filter, string? sort = null)
    {
        IQueryable<Order> query = Orders.AsQueryable();
        if (Fields.Filter(filter) is { } predicate) query = query.Where(predicate);
        if (Fields.Sort(sort) is { } order) query = order(query);
        return query.Select(o => o.Code).ToArray();
    }

    [Theory]
    [InlineData("total gt 100", "A-2,B-1")]
    [InlineData("state eq 'Paid' or state eq 2", "A-2,B-1")]
    [InlineData("total ge 50 and not (state eq 'Open')", "A-2,B-1")]
    [InlineData("customer contains 'Ltd' and total lt 100", "A-1")]
    [InlineData("customer eq 'O''Brien Ltd'", "B-1")]
    [InlineData("code startswith 'A' AND createdAt ge '2026-02-01'", "A-2")]
    [InlineData("code in ('A-1', 'B-1')", "A-1,B-1")]
    [InlineData("ownerId eq null", "A-1,B-1")]
    [InlineData("code gt 'A-2'", "B-1")]
    [InlineData("", "A-1,A-2,B-1")]
    public void Filters(string filter, string expected)
        => Assert.Equal(expected.Split(','), Run(filter));

    [Fact]
    public void Guid_values()
        => Assert.Equal(["A-2"], Run($"ownerId eq '{Owner}'"));

    [Fact]
    public void A_scope_stays_whatever_the_client_filters()
    {
        string[] Scoped(string? filter) => Orders.AsQueryable()
            .Where(Fields.Filter(filter, o => o.Total >= 100)).Select(o => o.Code).ToArray();

        Assert.Equal(["A-2", "B-1"], Scoped(null));
        Assert.Equal(["B-1"], Scoped("code startswith 'B'"));
        // "or" cannot widen the scope: the client's expression is ANDed as a whole.
        Assert.Equal(["A-2", "B-1"], Scoped("total lt 100 or total ge 0"));
        Assert.Empty(Scoped("code eq 'A-1'"));
    }

    [Fact]
    public void Sorting()
    {
        Assert.Equal(["B-1", "A-2", "A-1"], Run(null, "-total"));
        Assert.Equal(["A-1", "A-2", "B-1"], Run(null, "code,-createdAt"));
    }

    [Theory]
    [InlineData("secret eq 'x'")]                 // not allowed
    [InlineData("total gt 'abc'")]                // wrong type
    [InlineData("state eq 'Unknown'")]            // not an enum value
    [InlineData("total contains '1'")]            // text operator on a number
    [InlineData("total gt 1 and")]                // incomplete
    [InlineData("(total gt 1")]                   // unbalanced
    [InlineData("code eq 'open")]                 // unterminated
    [InlineData("total gt 1; drop table x")]      // stray characters
    [InlineData("total eq null")]                 // non-nullable
    public void Invalid_filters_are_rejected(string filter)
        => Assert.Throws<InvalidFilterException>(() => Fields.Filter(filter));

    [Fact]
    public void Limits_are_enforced()
    {
        Assert.Throws<InvalidFilterException>(() => Fields.Filter(string.Join(" or ", Enumerable.Repeat("total gt 1", 31))));
        Assert.Throws<InvalidFilterException>(() => Fields.Sort("customer"));
        Assert.Throws<InvalidFilterException>(() => Fields.Sort("secret"));
    }
}

public sealed class ExpensiveProducts : Specification<Product>
{
    public ExpensiveProducts(string prefix)
    {
        Where(p => p.Name.StartsWith(prefix));
        OrderBy(p => p.Name);
    }
}

public class SpecificationTests
{
    [Fact]
    public async Task Repository_runs_specifications()
    {
        await using var context = new ShopContext(new DbContextOptionsBuilder<ShopContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).UseIronNet().Options);
        var repository = new AsyncRepository<ShopContext, Product, Guid>(context);
        foreach (var name in new[] { "pro-b", "pro-a", "basic" })
            await repository.AddAsync(new Product { Id = Guid.NewGuid(), Name = name });
        await context.SaveChangesAsync();

        var spec = new ExpensiveProducts("pro");
        Assert.Equal(["pro-a", "pro-b"], (await repository.ListAsync(spec)).Select(p => p.Name));
        Assert.Equal(2, await repository.CountAsync(spec));
        Assert.Equal("pro-a", (await repository.FirstOrDefaultAsync(spec))!.Name);
        Assert.Equal(["pro-a"], (await repository.PaginateAsync(spec, 1, 1, p => p.Name)).Items);

        var notPro = spec.Not();
        Assert.Equal(["basic"], (await repository.ListAsync(notPro)).Select(p => p.Name));
        Assert.Equal(3, await repository.CountAsync(spec.Or(Specification<Product>.Create(p => p.Name == "basic"))));
        Assert.True(spec.And(Specification<Product>.Create(p => p.Name.EndsWith("a"))).IsSatisfiedBy(new Product { Name = "pro-a" }));
    }
}

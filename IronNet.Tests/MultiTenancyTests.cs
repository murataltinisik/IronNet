using System.Security.Claims;
using System.Text.Json;
using IronNet.Behaviors;
using IronNet.Core.Attributes;
using IronNet.Core.Entity;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.MultiTenancy;
using IronNet.Data.Conventions;
using IronNet.Data.History;
using IronNet.Data.MultiTenancy;
using IronNet.Data.Repositories;
using IronNet.MultiTenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Tests;

[TrackChanges]
public class Invoice : Entity<Guid>, ITenantEntity
{
    public string TenantId { get; set; } = string.Empty;
    public string Number { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    [SensitiveData] public string? Iban { get; set; }
    [IgnoreChanges] public int Views { get; set; }
}

[TrackChanges]
public class Note
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
}

public class TenantDb(DbContextOptions<TenantDb> options, ITenantContext tenant) : DbContext(options), ITenantDbContext
{
    public string? CurrentTenantId => tenant.TenantId;
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Note> Notes => Set<Note>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Invoice>().Property(i => i.Amount).HasConversion<double>();
        modelBuilder.ApplyIronNetMultiTenancy(this).ApplyIronNetConventions().ApplyIronNetChangeHistory();
    }
}

public sealed class FixedUser(string id) : ICurrentUserService
{
    public string? FamilyId => null;
    public string? UserId => id;
    public bool IsAuthenticated => true;
    public bool IsInRole(string role) => false;
    public bool HasPermission(string permission) => false;
    public IReadOnlyCollection<string> Roles => [];
    public IReadOnlyCollection<string> Permissions => [];
}

public sealed class MultiTenancyTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly IServiceProvider _services = new ServiceCollection().AddSingleton<ICurrentUserService>(new FixedUser("u-1")).BuildServiceProvider();

    public MultiTenancyTests()
    {
        _connection.Open();
        using var db = Create(null);
        db.Database.EnsureCreated();
    }

    private TenantDb Create(string? tenant)
    {
        var context = new TenantContext();
        context.Set(tenant);
        return new TenantDb(new DbContextOptionsBuilder<TenantDb>().UseSqlite(_connection).UseIronNet().UseIronNetChangeHistory(_services).Options, context);
    }

    [Fact]
    public async Task Each_tenant_sees_only_its_rows()
    {
        await using (var acme = Create("acme"))
        {
            acme.Invoices.Add(new Invoice { Id = Guid.NewGuid(), Number = "A-1" });
            await acme.SaveChangesAsync();
        }
        await using (var bolt = Create("bolt"))
        {
            bolt.Invoices.Add(new Invoice { Id = Guid.NewGuid(), Number = "B-1" });
            await bolt.SaveChangesAsync();
            Assert.Equal(["B-1"], await bolt.Invoices.Select(i => i.Number).ToListAsync());
            Assert.Equal(2, await bolt.Invoices.AcrossTenants().CountAsync());
        }
        await using (var none = Create(null))
            Assert.Empty(await none.Invoices.ToListAsync());

        await using var again = Create("acme");
        var invoice = await again.Invoices.SingleAsync();
        Assert.Equal("acme", invoice.TenantId);

        // withDeleted lifts soft delete only, never the tenant filter.
        var repository = new AsyncRepository<TenantDb, Invoice, Guid>(again);
        await repository.DeleteAsync(invoice);
        await again.SaveChangesAsync();
        Assert.Equal(0, await repository.CountAsync());
        Assert.Equal(["A-1"], (await repository.GetAllAsync(withDeleted: true)).Select(i => i.Number));
    }

    [Fact]
    public async Task Rows_cannot_cross_tenants()
    {
        await using var acme = Create("acme");
        acme.Invoices.Add(new Invoice { Id = Guid.NewGuid(), Number = "X", TenantId = "bolt" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => acme.SaveChangesAsync());
        acme.ChangeTracker.Clear();

        var invoice = new Invoice { Id = Guid.NewGuid(), Number = "Y" };
        acme.Invoices.Add(invoice);
        await acme.SaveChangesAsync();
        invoice.TenantId = "bolt";
        await Assert.ThrowsAsync<InvalidOperationException>(() => acme.SaveChangesAsync());

        await using var none = Create(null);
        none.Invoices.Add(new Invoice { Id = Guid.NewGuid(), Number = "Z" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => none.SaveChangesAsync());
    }

    [Fact]
    public async Task Changes_are_recorded()
    {
        await using var db = Create("acme");
        var invoice = new Invoice { Id = Guid.NewGuid(), Number = "A-1", Amount = 10, Iban = "TR00" };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        invoice.Amount = 12;
        invoice.Iban = "TR11";
        invoice.Views = 5;
        await db.SaveChangesAsync();

        invoice.Views = 6;            // ignored field only: no row
        await db.SaveChangesAsync();

        invoice.IsDeleted = true;
        await db.SaveChangesAsync();

        var history = await db.HistoryOf<Invoice>(invoice.Id).ToListAsync();
        Assert.Equal(["SoftDeleted", "Updated", "Created"], history.OrderByDescending(h => h.Action == "Created" ? 0 : h.Action == "Updated" ? 1 : 2).Select(h => h.Action));
        Assert.All(history, h => Assert.Equal("u-1", h.UserId));
        Assert.All(history, h => Assert.Equal("acme", h.TenantId));

        var updated = JsonDocument.Parse(history.Single(h => h.Action == "Updated").Changes).RootElement;
        Assert.Equal(2, updated.GetArrayLength());
        var amount = updated.EnumerateArray().Single(f => f.GetProperty("field").GetString() == "Amount");
        Assert.Equal(10, amount.GetProperty("old").GetDecimal());
        Assert.Equal(12, amount.GetProperty("new").GetDecimal());
        var iban = updated.EnumerateArray().Single(f => f.GetProperty("field").GetString() == "Iban");
        Assert.Equal("***", iban.GetProperty("new").GetString());
    }

    [Fact]
    public async Task Database_generated_keys_are_filled_in()
    {
        await using var db = Create("acme");
        var note = new Note { Text = "hi" };
        db.Notes.Add(note);
        await db.SaveChangesAsync();

        db.Notes.Remove(note);
        await db.SaveChangesAsync();

        var history = await db.HistoryOf<Note>(note.Id).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.Contains(history, h => h.Action == "Deleted" && h.Changes.Contains("\"old\":\"hi\""));
    }

    private static async Task<string?> Resolve(MultiTenancyOptions options, Action<HttpContext> setup)
    {
        var tenant = new TenantContext();
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        setup(context);
        string? seen = null;
        var middleware = new TenantResolutionMiddleware(_ => { seen = tenant.TenantId; return Task.CompletedTask; }, Microsoft.Extensions.Options.Options.Create(options));
        await middleware.InvokeAsync(context, tenant);
        return seen;
    }

    [Fact]
    public async Task Middleware_resolves_and_protects_the_tenant()
    {
        var options = new MultiTenancyOptions { Sources = [TenantSource.Claim, TenantSource.Header, TenantSource.Subdomain], RootDomain = "example.com" };

        Assert.Equal("acme", await Resolve(options, c => c.Request.Headers["X-Tenant"] = "acme"));
        Assert.Equal("bolt", await Resolve(options, c => c.Request.Host = new HostString("Bolt.example.com")));
        Assert.Null(await Resolve(options, c => c.Request.Host = new HostString("www.example.com")));
        Assert.Equal("acme", await Resolve(options, c =>
        {
            c.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", "acme")], "test"));
            c.Request.Host = new HostString("acme.example.com");
        }));

        // A token for acme cannot be used against bolt's subdomain.
        await Assert.ThrowsAsync<ForbiddenException>(() => Resolve(new MultiTenancyOptions { Sources = [TenantSource.Subdomain, TenantSource.Claim], RootDomain = "example.com" }, c =>
        {
            c.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("tenant_id", "acme")], "test"));
            c.Request.Host = new HostString("bolt.example.com");
        }));

        await Assert.ThrowsAsync<SafeException>(() => Resolve(options, c => c.Request.Headers["X-Tenant"] = "../etc"));
        await Assert.ThrowsAsync<SafeException>(() => Resolve(new MultiTenancyOptions { RequireTenant = true }, c => c.Request.Path = "/api/orders"));
        Assert.Null(await Resolve(new MultiTenancyOptions { RequireTenant = true }, c => c.Request.Path = "/health"));
    }

    [Fact]
    public void Cache_keys_are_tenant_scoped()
    {
        var tenant = new TenantContext();
        Assert.Equal("", CachingBehavior<IronNet.Tests.Dummy, string>.TenantScope(tenant));
        using (tenant.Use("acme"))
            Assert.Equal("tenant:acme:", CachingBehavior<IronNet.Tests.Dummy, string>.TenantScope(tenant));
        Assert.Null(tenant.TenantId);
    }

    public void Dispose() => _connection.Dispose();
}

public sealed class Dummy : MediatR.IRequest<string>;

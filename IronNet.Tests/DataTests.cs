using IronNet.Core.Common;
using IronNet.Core.Entity;
using IronNet.Data.Conventions;
using IronNet.Data.Repositories;
using IronNet.Data.UnitOfWork;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Tests;

public class Product : Entity<Guid>, IConcurrencyAware
{
    public string Name { get; set; } = string.Empty;
    public Guid ConcurrencyStamp { get; set; }
}

public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetConventions();
}

public class DataTests
{
    private static ShopContext NewContext() => new(new DbContextOptionsBuilder<ShopContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .UseIronNet()
        .Options);

    [Fact]
    public async Task Soft_delete_filter_interceptor_and_default_order()
    {
        await using var context = NewContext();
        var repository = new AsyncRepository<ShopContext, Product, Guid>(context);
        var unitOfWork = new UnitOfWork<ShopContext>(context);

        var older = new Product { Id = Guid.NewGuid(), Name = "older", CreatedAt = DateTime.UtcNow.AddDays(-1) };
        context.Add(older); // not through the repository: the interceptor stamps it
        await repository.AddAsync(new Product { Id = Guid.NewGuid(), Name = "newer" });
        await unitOfWork.SaveChangesAsync();

        Assert.NotEqual(default, older.UpdatedAt);
        Assert.NotEqual(Guid.Empty, older.ConcurrencyStamp);

        var page = await repository.PaginateAsync(1, 10);
        Assert.Equal(["newer", "older"], page.Items.Select(p => p.Name));

        var projected = await repository.PaginateAsync(1, 10, p => p.Name);
        Assert.Equal(["newer", "older"], projected.Items);

        older.IsDeleted = true; // tracked change without DeleteAsync
        await unitOfWork.SaveChangesAsync();

        Assert.NotNull(older.DeletedAt);
        Assert.Equal(1, await repository.CountAsync());
        Assert.Equal(2, await repository.CountAsync(withDeleted: true));
    }

    [Fact]
    public async Task Get_by_id_respects_tracking_flag()
    {
        await using var context = NewContext();
        var repository = new AsyncRepository<ShopContext, Product, Guid>(context);
        var id = Guid.NewGuid();
        await repository.AddAsync(new Product { Id = id, Name = "p" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await repository.GetByIdAsync(id, enableTracking: false);
        Assert.Empty(context.ChangeTracker.Entries());

        await repository.GetByIdAsync(id);
        Assert.Single(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Unit_of_work_does_not_dispose_the_shared_context()
    {
        await using var context = NewContext();
        new UnitOfWork<ShopContext>(context).Dispose();
        Assert.Equal(0, await context.Products.CountAsync());
    }

    [Fact]
    public async Task Execute_in_transaction_saves_changes()
    {
        await using var context = NewContext();
        var unitOfWork = new UnitOfWork<ShopContext>(context);

        await unitOfWork.ExecuteInTransactionAsync(async _ =>
        {
            context.Add(new Product { Id = Guid.NewGuid(), Name = "x" });
            return 0;
        });

        context.ChangeTracker.Clear();
        Assert.Equal(1, await context.Products.CountAsync());
    }
}

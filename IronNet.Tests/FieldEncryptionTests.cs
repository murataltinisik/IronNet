using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using IronNet.Data.Encryption;
using IronNet.Security.Encryption;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Tests.FieldEncryption;

public class Customer
{
    public int Id { get; set; }

    [Encrypted, System.ComponentModel.DataAnnotations.MaxLength(50)]
    public string Name { get; set; } = "";

    [Encrypted]
    public string? IdentityNumber { get; set; }

    [BlindIndex(nameof(IdentityNumber))]
    public string? IdentityNumberIndex { get; set; }

    [Encrypted(AllowPlaintext = true)]
    public string? Note { get; set; }
}

public class CrmContext(DbContextOptions<CrmContext> options, IEncryptionService encryption) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetEncryption(encryption);
}

public sealed class FieldEncryptionTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _services;

    public FieldEncryptionTests()
    {
        _connection.Open();
        var services = new ServiceCollection();
        var options = Options.Create(new EncryptionOptions { Key = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)i).ToArray()), BlindIndexKey = "index-secret" });
        services.AddSingleton(options);
        services.AddSingleton<IEncryptionService, EncryptionService>();
        services.AddSingleton<IBlindIndexer, BlindIndexer>();
        services.AddDbContext<CrmContext>((sp, o) => o.UseSqlite(_connection).UseIronNetEncryption(sp));
        _services = services.BuildServiceProvider();

        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<CrmContext>().Database.EnsureCreated();
    }

    private CrmContext NewContext() => _services.CreateScope().ServiceProvider.GetRequiredService<CrmContext>();

    private string Raw(string column)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT {column} FROM Customers LIMIT 1";
        return (string)command.ExecuteScalar()!;
    }

    [Fact]
    public async Task Values_are_encrypted_in_the_database_and_plain_in_code()
    {
        await using (var db = NewContext())
        {
            db.Customers.Add(new Customer { Name = "Ayşe Yılmaz", IdentityNumber = "12345678901" });
            await db.SaveChangesAsync();
        }

        Assert.StartsWith("v2:", Raw("Name"));
        Assert.DoesNotContain("Ayşe", Raw("Name"));
        Assert.StartsWith("v2:", Raw("IdentityNumber"));

        await using var read = NewContext();
        Customer customer = await read.Customers.SingleAsync();
        Assert.Equal("Ayşe Yılmaz", customer.Name);
        Assert.Equal("12345678901", customer.IdentityNumber);
    }

    [Fact]
    public async Task Blind_index_finds_an_encrypted_value_and_follows_changes()
    {
        var indexer = _services.GetRequiredService<IBlindIndexer>();
        await using (var db = NewContext())
        {
            db.Customers.AddRange(new Customer { Name = "A", IdentityNumber = "11111111111" }, new Customer { Name = "B", IdentityNumber = "22222222222" });
            await db.SaveChangesAsync();
        }

        await using (var db = NewContext())
        {
            string index = indexer.Compute(" 22222222222 ");
            Customer found = await db.Customers.SingleAsync(c => c.IdentityNumberIndex == index);
            Assert.Equal("B", found.Name);

            found.IdentityNumber = "33333333333";
            await db.SaveChangesAsync();
        }

        await using var check = NewContext();
        string newIndex = indexer.Compute("33333333333");
        Assert.Equal("B", (await check.Customers.SingleAsync(c => c.IdentityNumberIndex == newIndex)).Name);
        Assert.Equal(32, newIndex.Length);
    }

    [Fact]
    public async Task Plain_text_from_before_encryption_is_readable_where_allowed()
    {
        await using (var db = NewContext())
        {
            db.Customers.Add(new Customer { Name = "C" });
            await db.SaveChangesAsync();
        }
        using (var command = _connection.CreateCommand())
        {
            command.CommandText = "UPDATE Customers SET Note = 'written before encryption'";
            command.ExecuteNonQuery();
        }

        await using (var db = NewContext())
        {
            Customer customer = await db.Customers.SingleAsync();
            Assert.Equal("written before encryption", customer.Note);
            customer.Note += "!";
            await db.SaveChangesAsync();
        }
        Assert.StartsWith("v2:", Raw("Note"));
    }

    [Fact]
    public void Blind_index_does_not_depend_on_the_rotating_encryption_key()
    {
        var first = new BlindIndexer(Options.Create(new EncryptionOptions { Key = "old-key-0123456789", BlindIndexKey = "stable" }));
        var rotated = new BlindIndexer(Options.Create(new EncryptionOptions { Key = "new-key-0123456789", BlindIndexKey = "stable" }));
        var other = new BlindIndexer(Options.Create(new EncryptionOptions { Key = "new-key-0123456789", BlindIndexKey = "different" }));

        Assert.Equal(first.Compute("abc"), rotated.Compute("ABC "));
        Assert.NotEqual(first.Compute("abc", caseSensitive: true), first.Compute("ABC", caseSensitive: true));
        Assert.NotEqual(first.Compute("abc"), other.Compute("abc"));
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }
}
